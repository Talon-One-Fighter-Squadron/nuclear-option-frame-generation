using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

public sealed partial class NuclearDLSS
{
    const string VulkanLibrary="GfxPluginNuclearFSR";
    [DllImport(VulkanLibrary)] static extern IntPtr VulkanSetup(out int first);
    [DllImport(VulkanLibrary)] static extern int VulkanUpscaleAvailable();
    [DllImport(VulkanLibrary)] static extern IntPtr VulkanPackV2(ref VulkanInputs inputs);
    [DllImport(VulkanLibrary)] static extern int VulkanInputSizeV2();
    [DllImport(VulkanLibrary)] static extern ulong VulkanCockpitFramesV2();
    [DllImport(VulkanLibrary,CharSet=CharSet.Ansi)] static extern int VulkanStatus(out ulong total,out ulong generated,StringBuilder text,int capacity);
    [StructLayout(LayoutKind.Sequential)]
    struct VulkanInputs {
        public IntPtr depth,motion,hudless;
        public int width,height,reset;
        public float near,far,fov,deltaMs;
        public Vector3 position,up,right,forward;
        public IntPtr color,output;public int outWidth,outHeight;public float jitterX,jitterY;
        public IntPtr cockpitDepth,cockpitMotion,mergedDepth,backwardMotion,candidate;
        public float cockpitNear,cockpitFar;
        public int index,hasCockpit,nativePanel;
        public Matrix4x4 clipToPrev;
    }
    RenderTexture vkCandidate;
    IntPtr vkCandidatePtr;
    bool vulkan;
    ulong vkTotal,vkGenerated;
    string vulkanStartupNote;
    int vkWarmWidth,vkWarmHeight;
    // Unity reads this setting before it creates the graphics device. Append to
    // the original bytes so the game's other boot options and encoding survive.
    string ConfigureNextVulkanLaunch() {
        const string key="xrsdk-pre-init-library";
        string path=Path.Combine(Application.dataPath,"boot.config");
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            foreach(string line in File.ReadAllLines(path)) {
                var pair=line.Split(new[]{'='},2);
                if(pair.Length==2 && pair[0].Trim().Equals(key,StringComparison.OrdinalIgnoreCase))
                    return pair[1].Trim()==VulkanLibrary?null:"Vulkan startup is in use by another graphics plug-in.";
            }
            File.Copy(path,tmp);
            File.AppendAllText(tmp,Environment.NewLine+key+"="+VulkanLibrary+Environment.NewLine,new UTF8Encoding(false));
            File.Replace(tmp,path,null);
            return "Restart once using Steam's Vulkan option to enable FSR frame generation.";
        } catch(IOException){return "Could not update NuclearOption_Data/boot.config for Vulkan frame generation.";}
          catch(UnauthorizedAccessException){return "Vulkan setup needs write access to NuclearOption_Data/boot.config.";}
        finally {if(File.Exists(tmp))File.Delete(tmp);}
    }
    bool StartVulkan(){
        vulkan=true;usingFsr=true;
        // A valid library can return a null callback until the next Vulkan
        // launch. Never register an absent or unloadable library for startup.
        if(VulkanInputSizeV2()!=Marshal.SizeOf(typeof(VulkanInputs)))
            throw new InvalidOperationException("Update GfxPluginNuclearFSR.dll and NuclearOptionDLSS.dll together.");
        callback=VulkanSetup(out first);
        vulkanStartupNote=ConfigureNextVulkanLaunch();
        if(vulkanStartupNote!=null)Logger.LogInfo(vulkanStartupNote);
        if(callback!=IntPtr.Zero)return true;
        status=vulkanStartupNote??"The Unity Vulkan plug-in interface is unavailable.";Logger.LogWarning(status);return false;
    }
    void VulkanUpdate(){
        if(callback==IntPtr.Zero)return;
        max=VulkanStatus(out vkTotal,out vkGenerated,statusText,statusText.Capacity);
        string next=max==0 && vulkanStartupNote!=null?vulkanStartupNote:statusText.ToString();
        if(status!=next){Logger.LogInfo(next);status=next;}
        state=1;features=VulkanUpscaleAvailable()!=0?AdapterFeatures.FsrScaling:0;
        gameForeground=Application.isFocused;
        displayW=Screen.width;displayH=Screen.height;
        sizedMode=ActiveQuality;sizeReady=FsrSize(sizedMode,displayW,displayH,out optimalW,out optimalH);
        if(fg.Value && max>0 && (displayW!=vkWarmWidth || displayH!=vkWarmHeight)){
            vkWarmWidth=displayW;vkWarmHeight=displayH;Issue(1,IntPtr.Zero);
        }
        if(fpsOverlay.Value)UpdateRates();else rateStart=0;
        SampleVulkanPacing();
    }

    // Sample only when the user requests the FPS overlay. These are Unity base
    // frame intervals. Dispatch and present counts are separate render-thread data.
    readonly float[] intervals=new float[4096];
    int sampled,windowStart,windowWidth,windowHeight;
    bool windowPanel;
    Quality windowQuality;
    ulong startMerges,startGenerated,startPresents;
    double windowTime;
    void SampleVulkanPacing(){
        int previous=Time.frameCount-1;
        if(!fpsOverlay.Value || Count==0 || !CameraStateManager.i ||
           !(CameraStateManager.i.currentState is CameraCockpitState) ||
           frame.index!=previous || resolved!=previous || frame.generated==0 || frame.reset!=0){
            windowStart=-1;sampled=0;windowTime=0;return;
        }
        double now=Time.realtimeSinceStartupAsDouble;
        if(windowTime==0 || windowQuality!=ActiveQuality || windowPanel!=nativePanel.Value ||
           windowWidth!=displayW || windowHeight!=displayH || previous!=windowStart+sampled+1){
            windowTime=now;windowStart=previous;sampled=0;
            windowQuality=ActiveQuality;windowPanel=nativePanel.Value;
            windowWidth=displayW;windowHeight=displayH;
            startMerges=VulkanCockpitFramesV2();startGenerated=vkGenerated;startPresents=vkTotal;
            return;
        }
        intervals[sampled++]=Time.unscaledDeltaTime*1000f;
        if(now-windowTime<3 && sampled<intervals.Length)return;
        ulong merges=VulkanCockpitFramesV2();
        if(merges>=startMerges && vkGenerated>=startGenerated && vkTotal>=startPresents){
            Array.Sort(intervals,0,sampled);
            float Percentile(float q)=>intervals[Mathf.CeilToInt(q*sampled)-1];
            Logger.LogInfo(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Vulkan FSR window quality={0} panel={1} samples={2} cockpitDelta={3} generatedDelta={4} totalDelta={5} baseMsP50={6:F3} baseMsP95={7:F3} baseMsP99={8:F3} hudAge={9}",
                windowQuality,windowPanel,sampled,merges-startMerges,vkGenerated-startGenerated,vkTotal-startPresents,
                Percentile(.50f),Percentile(.95f),Percentile(.99f),previous-hudCaptureFrame));
        }
        windowTime=0;sampled=0;
    }
    IntPtr PackVulkan(ref Frame f){
        var v=new VulkanInputs{color=f.color,output=f.output,depth=f.depth,motion=f.motion,hudless=f.hudless,
            width=f.w,height=f.h,outWidth=f.ow,outHeight=f.oh,near=f.near,far=f.far,fov=f.fov,reset=f.reset,
            deltaMs=f.frameTimeMs,jitterX=f.jx,jitterY=f.jy,position=f.pos,up=f.up,right=f.right,forward=f.forward};
        v.cockpitDepth=f.cockpitDepth;v.cockpitMotion=f.cockpitMotion;
        v.mergedDepth=f.mergedDepth;v.backwardMotion=f.backwardMotion;
        v.candidate=vkCandidatePtr;v.cockpitNear=f.cockpitNear;v.cockpitFar=f.cockpitFar;
        v.clipToPrev=f.clipToPrev;
        v.index=f.index;v.hasCockpit=f.hasCockpit;v.nativePanel=(f.flags&8)!=0?1:0;
        return VulkanPackV2(ref v);
    }
}
