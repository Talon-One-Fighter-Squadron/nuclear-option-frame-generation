// Included inside Vulkan.cpp's private namespace. All calls record into Unity's
// current command buffer. Unity owns the images. We own views and descriptors.
struct VulkanPass {
    static constexpr uint32_t slotCount=12;
    struct Slot {
        VkDescriptorSet set{};
        VkImageView view[6]{};
        VkBuffer count{};
        VkDeviceMemory memory{};
        uint32_t* mapped{};
        uint64_t last{};
        bool used{};
    } slots[slotCount];
    VkDevice gpu{};
    VkSampler sampler{};
    VkDescriptorSetLayout layout{};
    VkPipelineLayout pipelineLayout{};
    VkPipeline pipeline{};
    VkDescriptorPool pool{};
    bool unavailable{};
    bool resolve{};
    uint64_t repairedTiles{};
    uint32_t repairReports{};
    struct Parameters {
        float clipToPrev[16],planes[4];
        uint32_t width,height,reset;
    };
    template<class T> T proc(const char* name)const{
        return reinterpret_cast<T>(scaleDevice.vkDeviceProcAddr(gpu,name));
    }
#define VKCALL(name) proc<PFN_##name>(#name)
    void releaseViews(Slot& s){
        for(auto& v:s.view)if(v){VKCALL(vkDestroyImageView)(gpu,v,nullptr);v={};}
    }
    void release(){
        if(gpu){
            if(pool)VKCALL(vkDestroyDescriptorPool)(gpu,pool,nullptr);
            for(auto& s:slots){
                releaseViews(s);
                if(s.mapped)VKCALL(vkUnmapMemory)(gpu,s.memory);
                if(s.count)VKCALL(vkDestroyBuffer)(gpu,s.count,nullptr);
                if(s.memory)VKCALL(vkFreeMemory)(gpu,s.memory,nullptr);
            }
            if(pipeline)VKCALL(vkDestroyPipeline)(gpu,pipeline,nullptr);
            if(pipelineLayout)VKCALL(vkDestroyPipelineLayout)(gpu,pipelineLayout,nullptr);
            if(layout)VKCALL(vkDestroyDescriptorSetLayout)(gpu,layout,nullptr);
            if(sampler)VKCALL(vkDestroySampler)(gpu,sampler,nullptr);
        }
        *this=VulkanPass{};
    }
    bool counter(Slot& s){
        VkBufferCreateInfo b{VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO};
        b.size=sizeof(uint32_t);b.usage=VK_BUFFER_USAGE_STORAGE_BUFFER_BIT;
        if(VKCALL(vkCreateBuffer)(gpu,&b,nullptr,&s.count)!=VK_SUCCESS)return false;
        VkMemoryRequirements req{};
        VKCALL(vkGetBufferMemoryRequirements)(gpu,s.count,&req);
        VkPhysicalDeviceMemoryProperties types{};
        auto instanceInfo=unity->Instance();
        auto props=reinterpret_cast<PFN_vkGetPhysicalDeviceMemoryProperties>(
            instanceInfo.getInstanceProcAddr(instanceInfo.instance,"vkGetPhysicalDeviceMemoryProperties"));
        if(!props)return false;
        props(scaleDevice.vkPhysicalDevice,&types);
        const auto flags=VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT|VK_MEMORY_PROPERTY_HOST_COHERENT_BIT;
        for(uint32_t i=0;i<types.memoryTypeCount;++i){
            if(!(req.memoryTypeBits&(1u<<i)) || (types.memoryTypes[i].propertyFlags&flags)!=flags)continue;
            VkMemoryAllocateInfo a{VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO,nullptr,req.size,i};
            if(VKCALL(vkAllocateMemory)(gpu,&a,nullptr,&s.memory)!=VK_SUCCESS)continue;
            if(VKCALL(vkBindBufferMemory)(gpu,s.count,s.memory,0)!=VK_SUCCESS)return false;
            void* ptr=nullptr;
            if(VKCALL(vkMapMemory)(gpu,s.memory,0,VK_WHOLE_SIZE,0,&ptr)!=VK_SUCCESS)return false;
            s.mapped=static_cast<uint32_t*>(ptr);
            return true;
        }
        return false;
    }
    bool init(bool check,const uint32_t* code,size_t bytes){
        gpu=scaleDevice.vkDevice;
        resolve=check;
        VkSamplerCreateInfo sample{VK_STRUCTURE_TYPE_SAMPLER_CREATE_INFO};
        sample.minFilter=sample.magFilter=check?VK_FILTER_LINEAR:VK_FILTER_NEAREST;
        sample.addressModeU=sample.addressModeV=sample.addressModeW=VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE;
        if(VKCALL(vkCreateSampler)(gpu,&sample,nullptr,&sampler)!=VK_SUCCESS)return false;
        uint32_t reads=check?2:4,writes=check?1:2;
        VkDescriptorSetLayoutBinding binding[6]{};
        for(uint32_t i=0;i<reads+writes+(check?1:0);++i){
            auto type=i<reads?VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER:
                i<reads+writes?VK_DESCRIPTOR_TYPE_STORAGE_IMAGE:VK_DESCRIPTOR_TYPE_STORAGE_BUFFER;
            binding[i]={i,type,1,VK_SHADER_STAGE_COMPUTE_BIT,nullptr};
        }
        VkDescriptorSetLayoutCreateInfo desc{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO};
        desc.bindingCount=check?4:6;desc.pBindings=binding;
        if(VKCALL(vkCreateDescriptorSetLayout)(gpu,&desc,nullptr,&layout)!=VK_SUCCESS)return false;
        VkPushConstantRange range{VK_SHADER_STAGE_COMPUTE_BIT,0,sizeof(Parameters)};
        VkPipelineLayoutCreateInfo pl{VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO};
        pl.setLayoutCount=1;pl.pSetLayouts=&layout;
        if(!check){pl.pushConstantRangeCount=1;pl.pPushConstantRanges=&range;}
        if(VKCALL(vkCreatePipelineLayout)(gpu,&pl,nullptr,&pipelineLayout)!=VK_SUCCESS)return false;
        VkDescriptorPoolSize sizes[]={
            {VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER,reads*slotCount},
            {VK_DESCRIPTOR_TYPE_STORAGE_IMAGE,writes*slotCount},
            {VK_DESCRIPTOR_TYPE_STORAGE_BUFFER,slotCount}};
        VkDescriptorPoolCreateInfo dp{VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO};
        dp.maxSets=slotCount;dp.poolSizeCount=check?3:2;dp.pPoolSizes=sizes;
        if(VKCALL(vkCreateDescriptorPool)(gpu,&dp,nullptr,&pool)!=VK_SUCCESS)return false;
        VkShaderModuleCreateInfo shader{VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO};
        shader.codeSize=bytes;shader.pCode=code;
        VkShaderModule module{};
        if(VKCALL(vkCreateShaderModule)(gpu,&shader,nullptr,&module)!=VK_SUCCESS)return false;
        VkComputePipelineCreateInfo ci{VK_STRUCTURE_TYPE_COMPUTE_PIPELINE_CREATE_INFO};
        ci.layout=pipelineLayout;ci.stage.sType=VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO;
        ci.stage.stage=VK_SHADER_STAGE_COMPUTE_BIT;ci.stage.module=module;ci.stage.pName="main";
        auto result=VKCALL(vkCreateComputePipelines)(gpu,VK_NULL_HANDLE,1,&ci,nullptr,&pipeline);
        VKCALL(vkDestroyShaderModule)(gpu,module,nullptr);
        return result==VK_SUCCESS;
    }
    bool ready(bool check,const uint32_t* code,size_t bytes){
        if(unavailable)return false;
        if(pipeline)return true;
        if(init(check,code,bytes))return true;
        release();unavailable=true;
        trace(check?"Vulkan resolve unavailable, retaining scene copy":"Vulkan cockpit pipeline unavailable, using world vectors");
        return false;
    }
    Slot* acquire(const UnityVulkanRecordingState& rec){
        for(auto& s:slots){
            if(s.used && (s.last>rec.safeFrameNumber || s.last==rec.currentFrameNumber))continue;
            releaseViews(s);
            if(!s.set){
                VkDescriptorSetAllocateInfo ai{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO};
                ai.descriptorPool=pool;ai.descriptorSetCount=1;ai.pSetLayouts=&layout;
                if(VKCALL(vkAllocateDescriptorSets)(gpu,&ai,&s.set)!=VK_SUCCESS)return nullptr;
                if(resolve && !counter(s)){unavailable=true;return nullptr;}
            }
            if(s.mapped){
                if(s.used && *s.mapped){
                    repairedTiles+=*s.mapped;
                    if(++repairReports<=3 || repairReports%300==0){
                        char msg[160];
                        sprintf_s(msg,"Vulkan FSR scene fallback tiles=%u cumulative=%llu",*s.mapped,
                                  static_cast<unsigned long long>(repairedTiles));
                        trace(msg);
                    }
                }
                *s.mapped=0;
            }
            s.used=false;
            return &s;
        }
        return nullptr; // No CPU or GPU stall when all descriptor sets are in flight.
    }
    bool run(const UnityVulkanRecordingState& rec,const UnityVulkanImage* images,const Inputs& f){
        Slot* slot=acquire(rec);
        if(!slot)return false;
        auto& s=*slot;
        auto cmd=rec.commandBuffer;
        VkDescriptorImageInfo info[6]{};
        VkWriteDescriptorSet update[6]{};
        const unsigned n=resolve?3:6;
        for(unsigned i=0;i<n;++i){
            const auto& img=images[i];
            const bool read=i<(resolve?2u:4u);
            VkImageViewCreateInfo view{VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO};
            view.image=img.image;view.format=img.format;view.viewType=VK_IMAGE_VIEW_TYPE_2D;
            view.subresourceRange={VK_IMAGE_ASPECT_COLOR_BIT,0,1,0,1};
            if(VKCALL(vkCreateImageView)(gpu,&view,nullptr,&s.view[i])!=VK_SUCCESS)return false;
            info[i]={read?sampler:VK_NULL_HANDLE,s.view[i],img.layout};
            update[i]={VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET};
            update[i].dstSet=s.set;update[i].dstBinding=i;update[i].descriptorCount=1;
            update[i].descriptorType=read?VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER:VK_DESCRIPTOR_TYPE_STORAGE_IMAGE;
            update[i].pImageInfo=&info[i];
        }
        VkDescriptorBufferInfo count{s.count,0,sizeof(uint32_t)};
        if(resolve){
            update[n]={VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET};
            update[n].dstSet=s.set;update[n].dstBinding=n;update[n].descriptorCount=1;
            update[n].descriptorType=VK_DESCRIPTOR_TYPE_STORAGE_BUFFER;update[n].pBufferInfo=&count;
        }
        VKCALL(vkUpdateDescriptorSets)(gpu,n+(resolve?1:0),update,0,nullptr);
        VKCALL(vkCmdBindPipeline)(cmd,VK_PIPELINE_BIND_POINT_COMPUTE,pipeline);
        VKCALL(vkCmdBindDescriptorSets)(cmd,VK_PIPELINE_BIND_POINT_COMPUTE,pipelineLayout,0,1,&s.set,0,nullptr);
        if(!resolve){
            Parameters p{};
            memcpy(p.clipToPrev,f.clipToPrev,sizeof(p.clipToPrev));
            p.planes[0]=f.nearZ;p.planes[1]=f.farZ;p.planes[2]=f.cockpitNear;p.planes[3]=f.cockpitFar;
            p.width=f.width;p.height=f.height;p.reset=f.reset!=0;
            VKCALL(vkCmdPushConstants)(cmd,pipelineLayout,VK_SHADER_STAGE_COMPUTE_BIT,0,sizeof(p),&p);
        }
        uint32_t w=resolve?f.outWidth:f.width,h=resolve?f.outHeight:f.height;
        VKCALL(vkCmdDispatch)(cmd,(w+7)/8,(h+7)/8,1);
        if(resolve){
            VkMemoryBarrier barrier{VK_STRUCTURE_TYPE_MEMORY_BARRIER};
            barrier.srcAccessMask=VK_ACCESS_SHADER_WRITE_BIT;barrier.dstAccessMask=VK_ACCESS_HOST_READ_BIT;
            VKCALL(vkCmdPipelineBarrier)(cmd,VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT,VK_PIPELINE_STAGE_HOST_BIT,
                                        0,1,&barrier,0,nullptr,0,nullptr);
        }
        s.last=rec.currentFrameNumber;s.used=true;
        return true;
    }
#undef VKCALL
} cockpitPass,resolvePass;
