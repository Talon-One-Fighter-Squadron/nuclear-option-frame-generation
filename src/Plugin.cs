using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.LowLevel;
using UnityEngine.Experimental.Rendering;

[BepInPlugin("local.nuclearoption.dlss","Nuclear Option DLSS","0.6.4")]
[BepInProcess("NuclearOption.exe")]
[DefaultExecutionOrder(-31000)]
public sealed partial class NuclearDLSS : BaseUnityPlugin
{
    const string Native="NuclearDLSSBridge";
    [DllImport(Native,CharSet=CharSet.Unicode)] static extern IntPtr Setup(string lib,string logs,out int first);
    [DllImport(Native,EntryPoint="PackV3")] static extern IntPtr Pack(ref Frame f);
    [DllImport(Native)] static extern int FrameSizeV3();
    [DllImport(Native)] static extern ulong TotalGenerated();
    [DllImport(Native)] static extern ulong LocalMemoryUsage();
    [DllImport(Native)] static extern int OptimalSize(int mode,int ow,int oh,out int w,out int h);
    [DllImport(Native,CharSet=CharSet.Ansi)] static extern void Status(out int state,out int max,out int dyn,out int frames,out int sr,StringBuilder text,int length);
    [DllImport(Native)] static extern ulong TotalPresents();
    [DllImport(Native)] static extern int UsingFsr();
    [DllImport(Native)] static extern int GetAdapterFeatures();
    [DllImport(Native)] static extern int HasReflex();
    [DllImport(Native)] static extern int GameIsForeground();
    [DllImport(Native)] static extern void Marker(int frame,int phase);
    [DllImport(Native)] static extern int BeginReflexFrame(int frame,int boost,uint frameLimitUs);
    [DllImport(Native)] static extern void PauseReflexInput();
    [DllImport(Native)] static extern void ReleaseReflexInput();
    [StructLayout(LayoutKind.Sequential)]
    struct Frame
    {
        public int index,mode,generated,reset,w,h,ow,oh;
        public float jx,jy,near,far,fov,aspect;
        // Unity stores columns contiguously. These bytes represent the transposed,
        // row-vector matrices required by Streamline.
        public Matrix4x4 proj,inverse,clipToPrev,prevToClip;
        public Vector3 pos,up,right,forward;
        public IntPtr color,depth,motion,output,hudless,final;
        public IntPtr diagnostic,cockpitDepth,cockpitMotion,mergedDepth,backwardMotion,ui;
        public float cockpitNear,cockpitFar;
        public int hasCockpit,flags;
        public IntPtr detailed,worldMotion;
        public float frameTimeMs;
    }
    enum Quality { Off=0, Performance=1, Balanced=2, Quality=3, UltraPerformance=4, DLAA=6 }
    static readonly Quality[] modes={Quality.Off,Quality.DLAA,Quality.Quality,Quality.Balanced,Quality.Performance,Quality.UltraPerformance};
    static NuclearDLSS self;
    enum FsrPreset {Off=0,Performance=1,Balanced=2,Quality=3,UltraPerformance=4,NativeAA=6}
    ConfigEntry<Quality> quality;
    ConfigEntry<FsrPreset> fsrQuality;
    ConfigEntry<bool> preferFsrScaling;
    bool HasDlssScaling {get{return (features&AdapterFeatures.DLSSSuperResolution)!=0;}}
    bool HasFsrScaling {get{return (features&AdapterFeatures.FsrScaling)!=0;}}
    bool FsrScaling {get{return HasFsrScaling && (!HasDlssScaling || preferFsrScaling.Value);}}
    bool NativePanelEnabled {get{return nativePanel.Value;}}
    void SelectQuality(int index){
        if(index<0 || index>=modes.Length)return;
        if(FsrScaling)fsrQuality.Value=(FsrPreset)modes[index];else quality.Value=modes[index];
    }
    static bool FsrSize(Quality mode,int width,int height,out int w,out int h){
        float scale=mode==Quality.Quality?1.5f:mode==Quality.Balanced?1.7f:mode==Quality.Performance?2f:mode==Quality.UltraPerformance?3f:1f;
        w=Math.Max(1,(int)(width/scale));h=Math.Max(1,(int)(height/scale));
        return mode!=Quality.Off && width>0 && height>0;
    }
    ConfigEntry<bool> fg,mfg,dynamic,nativePanel,forceSecondGen,reflexBoost;
    enum ViewMode { Off, Motion, Depth, Hudless, UI, Statistics }
    ConfigEntry<ViewMode> monitor;
    ConfigEntry<bool> capToRefresh,sharpen;
    bool needsReset, lowBase, disabled, previousCockpit;
    float slowTime,recoveryTime;
    int recorded=-1, lastReset=-1, resets, lastFactor;
    object previousState;
    Unit previousTarget;
    string diagnosticText="";
    double nextStats;
    bool Sharpening {get{return !vulkan && ActiveQuality!=Quality.Off && sharpen.Value;}}
    bool VisualBuffer {get{return !vulkan && (monitor.Value==ViewMode.Motion || monitor.Value==ViewMode.Depth);}}
    void Unavailable(string reason) {
        if(disabled)return;
        disabled=true;
        status=reason+" — game rendering restored";
        Logger.LogWarning(status);
    }
    static void OriginChanged(){if(self)self.needsReset=true;}
    // Bits shared with Bridge.cpp, queried from Unity's actual D3D12 adapter.
    [Flags] enum AdapterFeatures {Detected=1, DLSSSuperResolution=2, DLSSFrameGeneration=4,FsrScaling=32}
    AdapterFeatures features;
    ConfigEntry<string> provider;
    string startupPreference;
    bool CanUpscale {get{return HasDlssScaling || HasFsrScaling;}}
    bool CanSelectDLSS {get{return (features&AdapterFeatures.DLSSFrameGeneration)!=0;}}
    Quality ActiveQuality {get{return FsrScaling?(Quality)fsrQuality.Value:HasDlssScaling?quality.Value:Quality.Off;}}
    int ProviderIndex(string preference) {return FrameGenerationProvider.Index(preference,CanSelectDLSS);}
    bool usingFsr,hasReflex,fsrWarmRequested;
    string dlssInstallNote;
    void CheckDlssFiles(string dir) {
        if(SystemInfo.graphicsDeviceVendorID!=0x10de ||
           (SystemInfo.graphicsDeviceName??"").IndexOf("RTX",StringComparison.OrdinalIgnoreCase)<0)return;
        foreach(string file in new[]{"sl.interposer.dll","sl.common.dll","sl.dlss.dll","sl.dlss_g.dll",
                "sl.reflex.dll","sl.pcl.dll","nvngx_dlss.dll","nvngx_dlssg.dll"}) {
            if(File.Exists(Path.Combine(dir,file)))continue;
            dlssInstallNote="DLSS files missing. Run Setup.cmd and select DLSS.";
            Logger.LogInfo(dlssInstallNote+" Missing "+Path.Combine(dir,file));
            break; // FSR can still run without the optional NVIDIA files.
        }
    }
    static readonly string[] providers=FrameGenerationProvider.Names;
    string ProviderNote {get{
        if(vulkan)return status;
        if(state!=1) return null;
        if(ProviderIndex(provider.Value)!=ProviderIndex(startupPreference)) return "Restart Nuclear Option to use "+providers[ProviderIndex(provider.Value)]+".";
        if(max<1) return usingFsr?status:"Frame generation unavailable on this GPU or driver";
        return usingFsr?"Active provider: AMD FSR 3.1.6":"Active provider: NVIDIA DLSS";
    }}
    const string RefreshCapTitle="Limit FPS to Monitor Refresh";
    string refreshCapLabel=RefreshCapTitle;
    double nextRefreshCheck,monitorHz;
    uint displayPeriodUs;
    int reflexFrame=-1,appliedReflex;
    bool earlyReflex,reflexPacing;
    int displayW,displayH,optimalW,optimalH,lastFlags;
    Quality sizedMode;
    bool sizeReady;
    ConfigEntry<int> multiplier;
    ConfigEntry<bool> fpsOverlay;
    double rateStart;
    int rateFrame,rateMode;
    Quality rateQuality;
    ulong ratePresents,rateGenerated;
    string fpsText="";
    Harmony patches;
    IntPtr callback;
    int first,state,max,dyn,presented,evals,baseFrame=-1,resolved=-1,previousFrame=-2,previousId,previousMode=-1;
    bool loggedPrimary;
    int lastSubmitFrame=-1;
    bool gameForeground;
    string status="Initializing";
    readonly StringBuilder statusText=new StringBuilder(512);
    Camera baseCamera;
    Matrix4x4 projection,viewRotation,previousProjection,previousViewRotation;
    Vector2 frameJitter;
    int sampleFrame=-1,sampleCamera;
    int cockpitFrame=-1,cockpitStart=-1;
    float cockpitNear,cockpitFar,previousFov;
    int nativeFrame=-1,worldColorFrame=-1;
    bool warnedCockpitInputs;
    RenderTexture nativeDraw,detailed,worldMotion;
    Vector3 prevPos,prevForward;
    RenderTexture color,depth,motion,output,urpOutput,hudless,final;
    static readonly Vector2 FlipY=new Vector2(1,-1), TopLeft=new Vector2(0,1);
    RTHandle outputHandle;
    RenderTexture alternateHud; IntPtr alternateHudPtr; int hudCaptureFrame=-1;
    RenderTexture diagnostic,cockpitDepth,cockpitMotion,mergedDepth,backwardMotion,ui;
    Frame frame,geometry;
    IntPtr colorPtr,depthPtr,motionPtr,outputPtr,hudPtr,finalPtr;
    [ThreadStatic] static bool sizing;
    static AccessTools.FieldRef<UniversalCameraData,Matrix4x4> unjitteredProjection;
    readonly ScenePass pass=new ScenePass(Stage.World,RenderPassEvent.AfterRenderingTransparents+1);
    readonly ScenePass beforePass=new ScenePass(Stage.BeforeCockpit,RenderPassEvent.BeforeRenderingOpaques-1);
    readonly ScenePass afterPass=new ScenePass(Stage.AfterCockpit,RenderPassEvent.AfterRenderingTransparents+1);
    readonly ScenePass scalePass=new ScenePass(Stage.Scale,RenderPassEvent.BeforeRenderingPostProcessing);
    readonly ScenePass finalPass=new ScenePass(Stage.Display,RenderPassEvent.AfterRenderingPostProcessing);
    readonly NativePanel panelPass=new NativePanel();
    Camera gameplayCamera;
    bool InWorld {get{return gameplayCamera && gameplayCamera.isActiveAndEnabled && CameraStateManager.i;}}
    static bool Active {get{return self!=null && !self.disabled && self.state==1 && self.InWorld && (self.ActiveQuality==Quality.Off ? self.Count!=0 : self.sizeReady && self.ActiveQuality==self.sizedMode);}}
    int Count {get{return !disabled && !lowBase && fg.Value && max>0 && InWorld && !(nativeMenu && nativeMenu.isActiveAndEnabled) && Time.timeScale>0 && gameForeground && Application.isFocused ? (mfg.Value && max>1 ? (dynamic.Value && dyn!=0 ? -1 : Mathf.Clamp(multiplier.Value-1,1,max)):1):0;}}
    static bool Scene(Camera c) {return c && c.cameraType==CameraType.Game && !c.targetTexture && !c.orthographic && !c.stereoEnabled && c.rect==new Rect(0,0,1,1);}
    void Awake()
    {
        self=this;
        quality=Config.Bind("Graphics","SuperResolution",Quality.DLAA,"DLSS Super Resolution quality");
        preferFsrScaling=Config.Bind("Graphics","PreferFSRUpscaler",false,"Use AMD FSR 3.1 when both upscalers are available");
        fsrQuality=Config.Bind("Graphics","FSRSuperResolution",FsrPreset.Off,"FSR 3.1 temporal upscaling quality");
        fpsOverlay=Config.Bind("Display","ShowFPS",false,"Show Unity rendered FPS and the active provider's presentation rate during gameplay");
        forceSecondGen=Config.Bind("Graphics","ForceSecondGenerationModel",false,"Request model M for DLAA through Performance and model L for Ultra Performance");
        nativePanel=Config.Bind("Graphics","NativeInstruments",true,"Draw cockpit geometry and instrument markings at display resolution");
        fg=Config.Bind("Graphics","FrameGeneration",false,"Present interpolated frames in the game client area");
        provider=Config.Bind("Graphics",FrameGenerationProvider.Key,"","DLSS or FSR. An empty preference uses the active GPU's default. Restart after changing providers.");
        string normalized=FrameGenerationProvider.Normalize(provider.Value);
        if(normalized!=provider.Value) provider.Value=normalized;
        startupPreference=provider.Value;
        reflexBoost=Config.Bind("Graphics","ReflexBoost",false,"Use NVIDIA Reflex On + Boost during frame generation");
        capToRefresh=Config.Bind("Graphics","LimitFrameGenerationToMonitorRefresh",false,"Limit displayed FPS during frame generation to the active refresh rate of the monitor containing the game window");
        mfg=Config.Bind("Graphics","MultiFrameGeneration",false,"Use more than one generated frame when supported");
        dynamic=Config.Bind("Graphics","DynamicMultiplier",false,"Let NVIDIA choose the multiplier");
        multiplier=Config.Bind("Graphics","Multiplier",3,new ConfigDescription("Total displayed frames per rendered frame",new AcceptableValueRange<int>(3,6)));
        sharpen=Config.Bind("Graphics","SubtleSharpening",false,"Bounded detail recovery before cockpit and HUD composition in DX12");
        monitor=Config.Bind("Display","Diagnostics",ViewMode.Off,"DX12 render data thumbnail or reconstruction status");
        InstallGraphicsMenu();
        vulkan=SystemInfo.graphicsDeviceType==GraphicsDeviceType.Vulkan;
        if(!vulkan && SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D12) {
            status=SystemInfo.graphicsDeviceType+" active. Select Vulkan or DirectX 12 in Steam.";Logger.LogInfo(status);return;
        }
        string bridge=(vulkan?VulkanLibrary:Native)+".dll";
        string bridgePath=Path.Combine(Application.dataPath,"Plugins","x86_64",bridge);
        if(!File.Exists(bridgePath)){
            status=bridge+" missing. Extract both mod folders again.";
            Logger.LogError(status+" Expected "+bridgePath);
            return;
        }
        try {
            if(vulkan){if(!StartVulkan())return;}
            else{
                string dir=Path.Combine(Path.GetDirectoryName(Info.Location),"Runtime");
                CheckDlssFiles(dir);
                if(FrameSizeV3()!=Marshal.SizeOf(typeof(Frame)))throw new InvalidOperationException("Update NuclearDLSSBridge.dll and NuclearOptionDLSS.dll together.");
                callback=Setup(dir,Paths.BepInExRootPath,out first);
                if(callback==IntPtr.Zero)throw new InvalidOperationException("Unity D3D12 v7 plug-in interface unavailable");
            }
            unjitteredProjection=AccessTools.FieldRefAccess<UniversalCameraData,Matrix4x4>("m_ProjectionMatrix");
            patches=new Harmony("local.nuclearoption.dlss");
            // Observe completed rebases only. Do not alter the shift, units or simulation.
            Hook(typeof(FloatingOrigin),"ShiftRoots",null,"OriginChanged");
            Hook(typeof(UniversalRenderPipeline),"CreateCameraData","SizeBegin","SizeDescriptor","SizeEnd");
            Hook(typeof(UniversalRenderPipelineAsset),"get_renderScale",null,"Scale");
            Hook(typeof(UniversalRenderPipelineAsset),"get_upscalingFilter",null,"Filter");
            Hook(AccessTools.TypeByName("UnityEngine.Rendering.Universal.TemporalAA"),"CalculateJitterMatrix",null,"Jitter");
            Hook(typeof(ScriptableRenderer),"AddRenderPasses",null,"Enqueue");
            Hook(AccessTools.TypeByName("UnityEngine.Rendering.Universal.PostProcessPassRenderGraph"),
                 "RenderPostProcessingRenderGraph","DisplayPostTarget");
            var shaderVariables=AccessTools.Method(typeof(ScriptableRenderer),"SetPerCameraShaderVariables",new[]{typeof(RasterCommandBuffer),typeof(UniversalCameraData),typeof(Vector2Int),typeof(bool)});
            patches.Patch(shaderVariables,postfix:HM("WorldMipBias"));
            RenderPipelineManager.beginContextRendering+=RenderStart;
            RenderPipelineManager.beginCameraRendering+=SeparateCanopy;
            RenderPipelineManager.endCameraRendering+=RestoreCanopy;
            if(!vulkan){
                earlyReflex=SetReflexLoop(true);
                Issue(0,IntPtr.Zero);
            }
            StartCoroutine(EndFrames());
        } catch(Exception e) {
            var cause=e.GetBaseException();
            if(cause is DllNotFoundException || cause is BadImageFormatException)
                status="Could not load "+bridge+". Check Windows Security and the BepInEx log.";
            else if(cause is EntryPointNotFoundException)
                status="Mismatched "+bridge+". Replace both folders from the latest mod ZIP.";
            else status=cause.Message;
            Logger.LogError(status+" Graphics bridge at "+bridgePath);
            Logger.LogError(e); callback=IntPtr.Zero; if(patches!=null) patches.UnpatchSelf();
        }
    }
    void Hook(Type type,string method,string pre=null,string post=null,string cleanup=null) {
        var target=type==null?null:AccessTools.Method(type,method);
        if(target==null)throw new MissingMethodException(type?.FullName??"URP",method);
        patches.Patch(target,HM(pre),HM(post),null,HM(cleanup),null);
    }
    static HarmonyMethod HM(string n) {return n==null?null:new HarmonyMethod(typeof(NuclearDLSS),n);}
    // A scaled stack can change or discard its color attachment between cameras
    // on either API. Keep the existing native-resolution DX12 path.
    bool ProtectStack => vulkan || (ActiveQuality!=Quality.Off &&
        (optimalW<displayW || optimalH<displayH));
    static bool TargetCamera(Camera camera) {
        if(!Scene(camera))return false;
        if(camera==self.gameplayCamera || !self.ProtectStack)return true;
        // A later reflection, map or preview camera must not reuse the gameplay resolve.
        var main=self.gameplayCamera;
        return main && main.TryGetComponent<UniversalAdditionalCameraData>(out var data) &&
               data.cameraStack!=null && data.cameraStack.Contains(camera);
    }
    static void SizeBegin(Camera camera,out bool __state) {__state=sizing; sizing=Active && TargetCamera(camera) && self.ActiveQuality!=Quality.Off;}
    static void SizeEnd(bool __state) {sizing=__state;}
    static void SizeDescriptor(UniversalCameraData __result) {
        var cameraData=__result;
        if(!sizing) return;
        cameraData.cameraTargetDescriptor.width=self.optimalW;
        cameraData.cameraTargetDescriptor.height=self.optimalH;
        cameraData.cameraTargetDescriptor.msaaSamples=1;
        cameraData.cameraTargetDescriptor.bindMS=false;
        cameraData.antialiasing=AntialiasingMode.None;
    }
    static void WorldMipBias(RasterCommandBuffer cmd,UniversalCameraData cameraData) {
        if(!Active || self.ActiveQuality==Quality.Off || cameraData.renderType!=CameraRenderType.Base || !TargetCamera(cameraData.camera)) return;
        float ratio=cameraData.cameraTargetDescriptor.width/(float)Mathf.Max(1,cameraData.camera.pixelWidth);
        float bias=Mathf.Log(Mathf.Max(0.25f,ratio),2)-1f;
        cmd.SetGlobalVector("_GlobalMipBias",new Vector4(bias,Mathf.Pow(2,bias),0,0));
    }
    static void Scale(ref float __result) {
        if(!sizing) return;
        __result=self.optimalW/(float)self.displayW;
    }
    static void Filter(ref UpscalingFilterSelection __result) {if(sizing) __result=UpscalingFilterSelection.Linear;}
    static float Halton(int n,int b) {float x=0,s=1; while(n>0){s/=b;x+=s*(n%b);n/=b;}return x;}
    Vector2 WorldSample(Camera camera) {
        int frame=Time.frameCount;
        if(sampleFrame==frame && sampleCamera==camera.GetInstanceID()) return frameJitter;
        sampleCamera=camera.GetInstanceID();sampleFrame=frame;
        float scale=displayW/(float)Mathf.Max(1,optimalW);
        int phases=Mathf.Max(8,Mathf.CeilToInt(8*scale*scale));
        int i=(frame%phases)+1;
        frameJitter=new Vector2(Halton(i,2)-0.5f,Halton(i,3)-0.5f);
        return frameJitter;
    }
    static void Jitter(UniversalCameraData cameraData,ref Matrix4x4 __result) {
        if(!Active || self.ActiveQuality==Quality.Off || !TargetCamera(cameraData.camera)) return;
        cameraData.antialiasing=AntialiasingMode.None;
        if(cameraData.renderType!=CameraRenderType.Base) {__result=Matrix4x4.identity;return;}
        var d=cameraData.cameraTargetDescriptor; var j=self.WorldSample(cameraData.camera);
        __result=Matrix4x4.Translate(new Vector3(2*j.x/Mathf.Max(1,d.width),2*j.y/Mathf.Max(1,d.height),0));
    }
    static void Enqueue(ScriptableRenderer __instance,ref RenderingData renderingData) {
        var data=renderingData.cameraData;
        if(!Active || !TargetCamera(data.camera) || !(__instance is UniversalRenderer)) return;
        var p=self;
        if(data.renderType==CameraRenderType.Base) {
            p.recorded=-1;
            __instance.EnqueuePass(p.pass);
        } else if(data.camera.name=="cockpitRenderer" && p.baseFrame==Time.frameCount) {
            p.cockpitView=data.camera;
            // Asking for depth before opaque rendering makes URP run its depth
            // prepass. The later MSAA resolve can disagree with single-sample
            // object coverage and leave camera motion on the rim of the panel.
            // Keep MSAA for color and request the prepass only on this overlay.
            p.beforePass.ConfigureInput(data.cameraTargetDescriptor.msaaSamples>1 ?
                ScriptableRenderPassInput.Depth : ScriptableRenderPassInput.None);
            __instance.EnqueuePass(p.beforePass);
            __instance.EnqueuePass(p.afterPass);
            if(p.NativePanelEnabled && p.ActiveQuality!=Quality.Off) __instance.EnqueuePass(p.panelPass);
        }
        if(data.resolveFinalTarget) {
            if(p.ActiveQuality!=Quality.Off) __instance.EnqueuePass(p.scalePass);
            __instance.EnqueuePass(p.finalPass);
        }
    }
    // Stacked cameras normally reuse a render-resolution ping-pong buffer.
    // Keep the reconstructed image at display resolution through the final post pass.
    static void DisplayPostTarget(RenderGraph renderGraph,ContextContainer frameData,
        ref TextureHandle activeCameraColorTexture,ref TextureHandle postProcessingTarget) {
        if(!Active || self.ActiveQuality==Quality.Off) return;
        var camera=frameData.Get<UniversalCameraData>();
        var resources=frameData.Get<UniversalResourceData>();
        if(!camera.resolveFinalTarget || !TargetCamera(camera.camera) || resources.isActiveTargetBackBuffer ||
           !activeCameraColorTexture.IsValid() || !postProcessingTarget.IsValid()) return;
        var src=activeCameraColorTexture.GetDescriptor(renderGraph);
        if(src.width!=self.displayW || src.height!=self.displayH) return;
        var desc=postProcessingTarget.GetDescriptor(renderGraph);
        if(desc.width==src.width && desc.height==src.height) return;
        desc.width=src.width;
        desc.height=src.height;
        desc.name="Display resolution post processing";
        postProcessingTarget=renderGraph.CreateTexture(desc);
        resources.cameraColor=postProcessingTarget;
    }

    // Graph handles live only for this camera. Copy into persistent resources before
    // the next camera in the stack reuses depth and motion for its own geometry.
    enum Stage { World, BeforeCockpit, AfterCockpit, Scale, Display }
    sealed class ScenePass:ScriptableRenderPass {
        readonly Stage stage;
        sealed class Data {
            public Stage stage;
            public TextureHandle color,depth,velocity;
            public UniversalCameraData camera;
        }
        public ScenePass(Stage stage,RenderPassEvent when) {
            this.stage=stage;
            renderPassEvent=when;
            requiresIntermediateTexture=true;
            if(stage==Stage.World || stage==Stage.AfterCockpit)
                ConfigureInput(ScriptableRenderPassInput.Depth|ScriptableRenderPassInput.Motion);
        }
        public override void RecordRenderGraph(RenderGraph graph,ContextContainer frameData) {
            var p=self;
            var resources=frameData.Get<UniversalResourceData>();
            var camera=frameData.Get<UniversalCameraData>();
            var src=resources.activeColorTexture;
            if(p.disabled || !src.IsValid() || resources.isActiveTargetBackBuffer)return;
            bool vectors=stage==Stage.World || stage==Stage.AfterCockpit;
            if(vectors && (!resources.cameraDepthTexture.IsValid() || !resources.motionVectorColor.IsValid())) {
                if(p.vulkan && stage==Stage.AfterCockpit){
                    p.cockpitFrame=-1;
                    if(!p.warnedCockpitInputs){
                        p.warnedCockpitInputs=true;
                        p.Logger.LogWarning("Cockpit depth or motion missing, using the live scene and world vectors");
                    }
                    return;
                }
                p.Unavailable("Missing URP depth or motion texture on "+camera.camera.name);
                return;
            }
            if(stage==Stage.World) {
                var d=camera.cameraTargetDescriptor;
                if(d.width<16 || d.height<16) return;
                try {p.Targets(d.width,d.height,camera.camera.pixelWidth,camera.camera.pixelHeight);}
                catch(Exception e){p.Unavailable(e.Message);return;}
                p.recorded=Time.frameCount;
            } else if(p.baseFrame!=Time.frameCount && camera.renderType!=CameraRenderType.Base) return;
            if(p.recorded!=Time.frameCount || p.outputHandle==null)return;
            using(var builder=graph.AddUnsafePass<Data>("Nuclear Option scene",out var data,file: "src/Plugin.cs")) {
                data.stage=stage;
                data.camera=camera;
                data.color=src;
                bool restoreWorld=stage==Stage.BeforeCockpit && p.ProtectStack &&
                    !p.NativePanelEnabled && p.ActiveQuality!=Quality.Off;
                builder.UseTexture(src,restoreWorld?AccessFlags.ReadWrite:AccessFlags.Read);
                if(vectors) {
                    data.depth=resources.cameraDepthTexture;
                    data.velocity=resources.motionVectorColor;
                    builder.UseTexture(data.depth,AccessFlags.Read);
                    builder.UseTexture(data.velocity,AccessFlags.Read);
                }
                if(stage==Stage.Scale) {
                    var result=graph.ImportTexture(p.outputHandle);
                    builder.UseTexture(result,AccessFlags.Write);
                    resources.cameraColor=result;
                }
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc<Data>(Run);
            }
        }
        static void Run(Data data,UnsafeGraphContext context) {
            var p=self;
            var cmd=CommandBufferHelpers.GetNativeCommandBuffer(context.cmd);
            var camera=data.camera;
            RTHandle src=data.color;
            int frame=Time.frameCount;
            if(data.stage==Stage.World) {
                p.baseFrame=frame;
                if(p.ProtectStack){
                    p.cockpitStart=p.cockpitFrame=p.nativeFrame=p.worldColorFrame=p.hudCaptureFrame=-1;
                    // Capture before handing off to the overlay. A standalone
                    // camera goes straight to Scale, which reads its live color.
                    if(p.ActiveQuality!=Quality.Off && !camera.resolveFinalTarget){
                        cmd.Blit(src.nameID,p.color,FlipY,TopLeft);
                        p.worldColorFrame=frame;
                    }
                }
                p.baseCamera=camera.camera;
                p.projection=GL.GetGPUProjectionMatrix(unjitteredProjection(camera),false);
                p.viewRotation=camera.GetViewMatrix();
                p.viewRotation.SetColumn(3,new Vector4(0,0,0,1));
                cmd.Blit((RenderTargetIdentifier)data.depth,p.depth,FlipY,TopLeft);
                cmd.Blit((RenderTargetIdentifier)data.velocity,p.motion,FlipY,TopLeft);
            } else if(data.stage==Stage.BeforeCockpit) {
                // Without a native redraw, URP's scaled cockpit attachment must
                // start with the base scene before the glass and instruments blend.
                if(p.ProtectStack && !p.NativePanelEnabled && p.worldColorFrame==frame)
                    cmd.Blit(p.color,src.nameID,FlipY,TopLeft);
                if(!p.ProtectStack && p.NativePanelEnabled && p.ActiveQuality!=Quality.Off)cmd.Blit(src.nameID,p.color,FlipY,TopLeft);
                p.cockpitStart=frame;
            } else if(data.stage==Stage.AfterCockpit && p.cockpitStart==frame) {
                cmd.Blit((RenderTargetIdentifier)data.depth,p.cockpitDepth,FlipY,TopLeft);
                cmd.Blit((RenderTargetIdentifier)data.velocity,p.cockpitMotion,FlipY,TopLeft);
                p.cockpitNear=camera.camera.nearClipPlane;
                p.cockpitFar=camera.camera.farClipPlane;
                p.cockpitFrame=frame;
            } else if(data.stage==Stage.Scale) {
                if(!p.disabled && p.nativeFrame==frame && p.resolved==frame)cmd.Blit(p.nativeDraw,p.urpOutput);
                else if(p.disabled || p.baseFrame!=frame || p.resolved==frame || src==null || !src.rt){
                    // Stage.Scale has already redirected URP. Never leave that destination unwritten.
                    cmd.Blit((RenderTargetIdentifier)data.color,p.urpOutput);
                    p.needsReset=true;
                }
                else BuildScene(cmd,src,true);
            } else if(data.stage==Stage.Display && !p.disabled && p.baseFrame==frame) {
                if(p.ActiveQuality==Quality.Off) BuildScene(cmd,src,false);
                else if(p.resolved==frame && p.frame.generated!=0) {
                    cmd.Blit(src.nameID,p.hudless,FlipY,TopLeft);
                    p.hudCaptureFrame=frame;
                }
            }
        }
    }
    sealed class NativePanel : ScriptableRenderPass {
        readonly List<ShaderTagId> tags=new List<ShaderTagId>{new ShaderTagId("UniversalForward"),
            new ShaderTagId("UniversalForwardOnly"),new ShaderTagId("SRPDefaultUnlit")};
        static readonly int scaled=Shader.PropertyToID("_ScaledScreenParams");
        public NativePanel(){renderPassEvent=RenderPassEvent.AfterRenderingTransparents+2;}
        static Vector4 ScreenParams(int w,int h){return new Vector4(w,h,1f+1f/w,1f+1f/h);}
        sealed class Data {public RendererListHandle opaque,transparent;}
        public override void RecordRenderGraph(RenderGraph graph,ContextContainer frameData) {
            var camera=frameData.Get<UniversalCameraData>();
            var scene=frameData.Get<UniversalRenderingData>();
            var light=frameData.Get<UniversalLightData>();
            RendererListHandle MakeList(RenderQueueRange range,SortingCriteria sort) {
                var drawing=CreateDrawingSettings(tags,scene,camera,light,sort);
                var filter=new FilteringSettings(range,camera.camera.cullingMask);
                return graph.CreateRendererList(new RendererListParams(scene.cullResults,drawing,filter));
            }
            using(var builder=graph.AddUnsafePass<Data>("Native instruments",out var data,file: "src/Plugin.cs")) {
                data.opaque=MakeList(RenderQueueRange.opaque,SortingCriteria.CommonOpaque);
                data.transparent=MakeList(RenderQueueRange.transparent,SortingCriteria.CommonTransparent);
                builder.UseRendererList(data.opaque);
                builder.UseRendererList(data.transparent);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc<Data>(DrawPanel);
            }
        }
        static void DrawPanel(Data data,UnsafeGraphContext context) {
            var p=self;
            if(p.disabled || p.cockpitFrame!=Time.frameCount || !p.nativeDraw || p.baseFrame!=Time.frameCount)return;
            var cmd=CommandBufferHelpers.GetNativeCommandBuffer(context.cmd);
            if(p.resolved==Time.frameCount || (p.ProtectStack && p.worldColorFrame!=Time.frameCount))return;
            p.nativeFrame=Time.frameCount;
            BuildScene(cmd,null,true);
            // The world is now reconstructed. Let the original opaque, glass
            // and instrument shaders blend over it in the same linear space.
            cmd.Blit(p.Sharpening?p.detailed:p.output,p.nativeDraw,FlipY,TopLeft);
            if(p.ProtectStack)cmd.SetRenderTarget(p.nativeDraw,RenderBufferLoadAction.Load,RenderBufferStoreAction.Store);
            else cmd.SetRenderTarget(p.nativeDraw);
            cmd.SetViewport(new Rect(0,0,p.output.width,p.output.height));
            cmd.SetGlobalVector(scaled,ScreenParams(p.output.width,p.output.height));
            cmd.ClearRenderTarget(true,false,Color.clear);
            cmd.DrawRendererList(data.opaque);
            cmd.DrawRendererList(data.transparent);
            cmd.SetGlobalVector(scaled,ScreenParams(p.color.width,p.color.height));
        }
    }

    static RenderTexture Tex(int w,int h,GraphicsFormat format,string name,bool uav=false) {
        var d=new RenderTextureDescriptor(w,h,format,0){msaaSamples=1,enableRandomWrite=uav};
        var t=new RenderTexture(d){name="Nuclear DLSS "+name,filterMode=FilterMode.Bilinear};
        if(!t.Create()) throw new InvalidOperationException("Allocating "+name); return t;
    }
    void Targets(int w,int h,int ow,int oh) {
        if(color && color.width==w && color.height==h && output.width==ow && output.height==oh) {
            OptionalTargets(w,h,ow,oh);
            return;
        }
        Release();
        color=Tex(w,h,GraphicsFormat.R16G16B16A16_SFloat,"scene");
        depth=Tex(w,h,GraphicsFormat.R32_SFloat,"depth");
        motion=Tex(w,h,GraphicsFormat.R16G16_SFloat,"velocity");
        output=Tex(ow,oh,GraphicsFormat.R16G16B16A16_SFloat,"resolve",true);
        urpOutput=Tex(ow,oh,GraphicsFormat.R16G16B16A16_SFloat,"URP display resolve");
        outputHandle=RTHandles.Alloc(urpOutput);
        hudless=Tex(ow,oh,GraphicsFormat.R8G8B8A8_SRGB,"HUD-less SDR");
        if(vulkan)alternateHud=Tex(ow,oh,GraphicsFormat.R8G8B8A8_SRGB,"second HUD-less frame");
        else final=Tex(ow,oh,GraphicsFormat.R8G8B8A8_SRGB,"display SDR");
        colorPtr=color.GetNativeTexturePtr(); depthPtr=depth.GetNativeTexturePtr(); motionPtr=motion.GetNativeTexturePtr();
        outputPtr=output.GetNativeTexturePtr(); hudPtr=hudless.GetNativeTexturePtr(); finalPtr=final?final.GetNativeTexturePtr():IntPtr.Zero;
        if(vulkan){
            alternateHudPtr=alternateHud.GetNativeTexturePtr();
        }
        var rg=GraphicsFormat.R16G16_SFloat; var r=GraphicsFormat.R32_SFloat;
        cockpitDepth=Tex(w,h,r,"cockpit depth"); cockpitMotion=Tex(w,h,rg,"cockpit velocity");
        mergedDepth=Tex(w,h,r,"composed depth",true);
        // RGBA16F avoids an optional storage-image feature on Vulkan. FSR reads XY.
        backwardMotion=Tex(w,h,vulkan?GraphicsFormat.R16G16B16A16_SFloat:rg,"composed velocity",true);
        if(!vulkan)ui=Tex(ow,oh,GraphicsFormat.R8G8B8A8_UNorm,"premultiplied HUD",true);
        geometry=new Frame{
            cockpitDepth=cockpitDepth.GetNativeTexturePtr(),cockpitMotion=cockpitMotion.GetNativeTexturePtr(),
            mergedDepth=mergedDepth.GetNativeTexturePtr(),backwardMotion=backwardMotion.GetNativeTexturePtr(),
            ui=ui?ui.GetNativeTexturePtr():IntPtr.Zero};
        OptionalTargets(w,h,ow,oh);
        previousFrame=-2;
    }
    void OptionalTargets(int w,int h,int ow,int oh) {
        if(VisualBuffer && !diagnostic) {
            diagnostic=Tex(w,h,GraphicsFormat.R8G8B8A8_UNorm,"diagnostic",true);
            geometry.diagnostic=diagnostic.GetNativeTexturePtr();
        }
        if(ActiveQuality==Quality.Off)return;
        if(vulkan && !vkCandidate){
            // The native SR dispatch has its own destination. It must not destroy the scene fallback.
            vkCandidate=Tex(ow,oh,GraphicsFormat.R16G16B16A16_SFloat,"FSR candidate",true);
            vkCandidatePtr=vkCandidate.GetNativeTexturePtr();
        }
        if(Sharpening && !detailed) {
            detailed=Tex(ow,oh,GraphicsFormat.R16G16B16A16_SFloat,"native composite",true);
            geometry.detailed=detailed.GetNativeTexturePtr();
        }
        if(!nativeDraw && NativePanelEnabled)CreatePanelTargets(w,h,ow,oh);
    }
    void CreatePanelTargets(int w,int h,int ow,int oh) {
        var rgba=GraphicsFormat.R16G16B16A16_SFloat;
        var cockpitDesc=new RenderTextureDescriptor(ow,oh,rgba,24){msaaSamples=vulkan?1:2};
        cockpitDesc.msaaSamples=SystemInfo.GetRenderTextureSupportedMSAASampleCount(cockpitDesc);
        nativeDraw=new RenderTexture(cockpitDesc){name="Nuclear DLSS native instrument geometry"};
        if(!nativeDraw.Create()) throw new InvalidOperationException("Allocating native cockpit color and depth");
        if(vulkan)return; // Native panel SR uses the original world motion.
        worldMotion=Tex(w,h,GraphicsFormat.R16G16_SFloat,"world backward motion",true);
        geometry.worldMotion=worldMotion.GetNativeTexturePtr();
    }
    void Release() {
        if(outputHandle!=null){outputHandle.Release();outputHandle=null;}
        foreach(var t in new[]{vkCandidate,alternateHud,color,depth,motion,output,urpOutput,hudless,final,diagnostic,cockpitDepth,cockpitMotion,mergedDepth,backwardMotion,ui,nativeDraw,detailed,worldMotion}) if(t) Destroy(t);
        vkCandidatePtr=IntPtr.Zero;
        vkCandidate=alternateHud=color=depth=motion=output=urpOutput=hudless=final=null;
        nativeDraw=detailed=worldMotion=null;
        diagnostic=cockpitDepth=cockpitMotion=mergedDepth=backwardMotion=ui=null;
        geometry=default(Frame);
    }
    static void BuildScene(CommandBuffer cmd,RTHandle source,bool early)
    {
        var p=self; int index=Time.frameCount;
        bool native=p.nativeFrame==index;
        if(p.baseFrame!=index || p.resolved==index || (!native && (source==null || !source.rt))) return;
        var cam=p.baseCamera; var tr=cam.transform;
        var q=p.ActiveQuality;
        bool cockpit=p.cockpitFrame==index;
        var manager=CameraStateManager.i;
        object currentState=manager?manager.currentState:null;
        Unit target=manager?manager.followingUnit:null;
        int factor=cam.name=="Menu Camera"?0:p.Count;
        float zoom=Mathf.Abs(cam.fieldOfView-p.previousFov);
        bool reset=p.needsReset || p.previousFrame!=index-1 || cam.GetInstanceID()!=p.previousId ||
            (int)q!=p.previousMode || p.lastFactor!=factor || p.previousCockpit!=cockpit ||
            !ReferenceEquals(currentState,p.previousState) || !ReferenceEquals(target,p.previousTarget) ||
            (tr.position-p.prevPos).sqrMagnitude>10000 || Vector3.Dot(tr.forward,p.prevForward)<.7f ||
            zoom>Mathf.Max(5f,p.previousFov*.20f) || Time.unscaledDeltaTime>.25f;
        p.needsReset=false;p.previousCockpit=cockpit;p.lastFactor=factor;p.previousState=currentState;p.previousTarget=target;
        int flags=(p.forceSecondGen.Value?1:0)|(early?2:0)|(QualitySettings.vSyncCount>0?4:0);
        if(p.nativeFrame==index) flags|=8;
        if(p.FsrScaling)flags|=16;
        if(p.Sharpening)flags|=32;
        if(p.VisualBuffer)flags|=(int)p.monitor.Value<<8;
        reset|=(flags&27)!=(p.lastFlags&27);
        // Relative translation avoids subtracting two large world-space projection matrices near a floating-origin shift.
        var delta=reset?Matrix4x4.identity:p.previousProjection*p.previousViewRotation*Matrix4x4.Translate(tr.position-p.prevPos)*p.viewRotation.inverse*p.projection.inverse;
        var j=q!=Quality.Off && p.sampleFrame==index && p.sampleCamera==cam.GetInstanceID()?p.frameJitter:Vector2.zero;
        p.lastFlags=flags;
        if(reset){p.resets++;p.lastReset=index;}
        p.frame=new Frame{index=index,mode=(int)q,generated=factor,reset=reset?1:0,flags=flags,
            w=p.color.width,h=p.color.height,ow=p.output.width,oh=p.output.height,
            // The projected image moves right/down by (+x,-y) in the top-left DXGI texture.
            // History UV lookup below maps in the opposite direction.
            jx=j.x,jy=-j.y,near=cam.nearClipPlane,far=cam.farClipPlane,fov=cam.fieldOfView*Mathf.Deg2Rad,aspect=cam.aspect,
            proj=p.projection,inverse=p.projection.inverse,clipToPrev=delta,prevToClip=delta.inverse,
            pos=tr.position,up=tr.up,right=tr.right,forward=tr.forward,
            color=p.colorPtr,depth=p.depthPtr,motion=p.motionPtr,output=p.outputPtr,
            diagnostic=p.VisualBuffer?p.geometry.diagnostic:IntPtr.Zero,
            cockpitDepth=p.geometry.cockpitDepth,cockpitMotion=p.geometry.cockpitMotion,mergedDepth=p.geometry.mergedDepth,
            backwardMotion=p.geometry.backwardMotion,ui=p.geometry.ui,
            cockpitNear=p.cockpitNear,cockpitFar=p.cockpitFar,hasCockpit=p.cockpitFrame==index?1:0,
            detailed=p.Sharpening?p.geometry.detailed:IntPtr.Zero,worldMotion=native?p.geometry.worldMotion:IntPtr.Zero,
            frameTimeMs=Time.unscaledDeltaTime*1000f};
        // Normalize the URP intermediates to the DXGI scanout orientation before NGX sees them.
        if(!native && (q!=Quality.Off || p.vulkan))cmd.Blit(source.nameID,p.color,FlipY,TopLeft);
        if(q!=Quality.Off) cmd.Blit(p.color,p.output); // Keep a valid scene even if reconstruction fails.
        if(p.vulkan){
            if(q!=Quality.Off){
                var packed=p.PackVulkan(ref p.frame);
                if(packed!=IntPtr.Zero)cmd.IssuePluginEventAndData(p.callback,p.first+2,packed);
            }
            var old=p.hudless;p.hudless=p.alternateHud;p.alternateHud=old;
            var ptr=p.hudPtr;p.hudPtr=p.alternateHudPtr;p.alternateHudPtr=ptr;
        }
        // The native path has no SR input blit. Finish the HUD-less copy
        // before dispatch so Unity submits this stack's depth/velocity
        // writes ahead of the external D3D12 command list.
        if(!early && p.frame.generated!=0) {
            cmd.Blit(source.nameID,p.hudless,FlipY,TopLeft);
            p.hudCaptureFrame=index;
        }
        if(!p.vulkan)cmd.IssuePluginEventAndData(p.callback,p.first+1,Pack(ref p.frame));
        if(!native && q!=Quality.Off) cmd.Blit(p.Sharpening?p.detailed:p.output,p.urpOutput,FlipY,TopLeft);
        p.prevPos=tr.position;p.prevForward=tr.forward;p.previousProjection=p.projection;p.previousViewRotation=p.viewRotation;
        p.previousFov=cam.fieldOfView;p.previousFrame=index;
        p.previousId=cam.GetInstanceID();p.previousMode=(int)q;p.resolved=index;
    }
    void Issue(int op,IntPtr data) {
        var cmd=CommandBufferPool.Get("Nuclear Option DLSS"); cmd.IssuePluginEventAndData(callback,first+op,data);
        Graphics.ExecuteCommandBuffer(cmd); CommandBufferPool.Release(cmd);
    }
    IEnumerator EndFrames() {
        var end=new WaitForEndOfFrame();
        while(true) {
            yield return end;
            if(state!=1) continue;
            if(Count!=0 && resolved==Time.frameCount && frame.generated!=0 && hudCaptureFrame==Time.frameCount && (vulkan || final)) {
                if(!usingFsr) ScreenCapture.CaptureScreenshotIntoRenderTexture(final);
                frame.hudless=hudPtr; frame.final=finalPtr;
                if(vulkan)Issue(0,PackVulkan(ref frame));else Issue(2,Pack(ref frame));
            } else if(!vulkan) Issue(4,(IntPtr)Time.frameCount);
        }
    }
    void UpdateRateGuard() {
        if(fg.Value && gameForeground && Time.timeScale>0 && max>0) {
            float dt=Mathf.Min(Time.unscaledDeltaTime,.1f);
            slowTime=dt>.05f?slowTime+dt:Mathf.Max(0,slowTime-dt);
            recoveryTime=dt<1f/26?recoveryTime+dt:0;
            if(!lowBase && slowTime>.8f){lowBase=true;Logger.LogInfo("Frame generation paused due to sustained low render rate");}
            if(lowBase && recoveryTime>1){lowBase=false;slowTime=0;}
        } else {slowTime=recoveryTime=0;lowBase=false;}
    }
    void Update() {
        if(callback==IntPtr.Zero || disabled)return;
        if(vulkan){VulkanUpdate();UpdateRateGuard();return;}
        UpdateRateGuard();
        int before=state; Status(out state,out max,out dyn,out presented,out evals,statusText,statusText.Capacity);status=statusText.ToString();
        features=(AdapterFeatures)GetAdapterFeatures();
        usingFsr=UsingFsr()!=0;hasReflex=HasReflex()!=0;
        gameForeground=state==1 && max>0 && GameIsForeground()!=0;
        if(state==1 && (capToRefresh.Value || (nativeMenu && nativeMenu.isActiveAndEnabled))) UpdateMonitorRefresh();
        if(before!=state || (max>0 && !loggedPrimary)) {Logger.LogInfo(status+" | generated frames supported: "+max);loggedPrimary=max>0;}
        if(state==1) {
            int w=Screen.width,h=Screen.height;
            bool warmFsr=usingFsr && max>0 && fg.Value && w>0 && h>0;
            if(warmFsr && (!fsrWarmRequested || displayW!=w || displayH!=h)) Issue(6,IntPtr.Zero);
            fsrWarmRequested=warmFsr;
            if(w>0 && h>0 && (displayW!=w || displayH!=h)) {
                displayW=w;displayH=h;
                if(HasDlssScaling) Issue(5,(IntPtr)(((long)w<<32)|(uint)h));
            }
            sizedMode=ActiveQuality;
            sizeReady=FsrScaling?FsrSize(sizedMode,w,h,out optimalW,out optimalH):HasDlssScaling && OptimalSize((int)sizedMode,w,h,out optimalW,out optimalH)!=0;
        }
        if(fpsOverlay.Value && state==1) UpdateRates();
        else rateStart=0;
        // Some Unity systems replace the player loop after scene load.
        if(reflexFrame!=Time.frameCount) StartReflexFrame();
    }
    struct ReflexInputStage {}
    void UpdateMonitorRefresh() {
        double now=Time.realtimeSinceStartupAsDouble;
        if(now<nextRefreshCheck) return;
        nextRefreshCheck=now+1;
        var rate=Screen.mainWindowDisplayInfo.refreshRate;
        double hz=rate.denominator>0 ? (double)rate.numerator/rate.denominator : 0;
        if(hz<1) hz=0;
        if(hz==monitorHz && refreshCapLabel!=RefreshCapTitle) return;
        monitorHz=hz;
        displayPeriodUs=hz>0 ? (uint)Math.Ceiling(1000000.0/hz) : 0;
        refreshCapLabel=hz>0 ? RefreshCapTitle+" ("+hz.ToString("0.##")+" Hz)" : RefreshCapTitle+" (unavailable)";
    }
    static bool SetReflexLoop(bool install) {
        var loop=PlayerLoop.GetCurrentPlayerLoop();
        for(int i=0;i<loop.subSystemList.Length;i++) {
            var phase=loop.subSystemList[i];
            if(phase.type!=typeof(UnityEngine.PlayerLoop.EarlyUpdate)) continue;
            var list=new List<PlayerLoopSystem>(phase.subSystemList);
            int removed=list.RemoveAll(x=>x.type==typeof(ReflexInputStage));
            if(!install && removed==0) return false;
            if(install) list.Insert(0,new PlayerLoopSystem{type=typeof(ReflexInputStage),updateDelegate=StartReflexFrame});
            phase.subSystemList=list.ToArray();
            loop.subSystemList[i]=phase;
            PlayerLoop.SetPlayerLoop(loop);
            return true;
        }
        return false;
    }
    static void StartReflexFrame() {
        var p=self;
        if(!p) return;
        if(p.state!=1 || !p.hasReflex || p.Count==0) {
            if(p.reflexPacing) {PauseReflexInput();p.reflexPacing=false;p.appliedReflex=0;}
            return;
        }
        int frame=Time.frameCount;
        if(p.reflexFrame==frame) return;
        p.reflexFrame=frame;
        p.reflexPacing=true;
        uint limit=p.capToRefresh.Value && (p.usingFsr || p.presented>0) ? p.displayPeriodUs*(p.usingFsr?2u:1u) : 0;
        p.appliedReflex=BeginReflexFrame(frame,p.reflexBoost.Value?1:0,limit);
    }
    // Window structures are sometimes part of a whole cabin or a door.
    // Preserve their shadows. Only the close camera should shade them.
    readonly List<Renderer> canopyFrames=new List<Renderer>();
    readonly List<Renderer> hiddenFrames=new List<Renderer>();
    readonly List<Renderer> candidates=new List<Renderer>();
    int canopyDraws;
    Transform cachedCockpit;
    Camera cockpitView;
    static bool CabinStructure(string name) {
        return name.StartsWith("canopyFrame",StringComparison.OrdinalIgnoreCase) ||
               name.Equals("cockpit",StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("cockpit_int",StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("cockpit_LOD",StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("door_",StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("windowMount",StringComparison.OrdinalIgnoreCase) ||
               name.Equals("tacScreen",StringComparison.OrdinalIgnoreCase) ||
               name.Equals("dash",StringComparison.OrdinalIgnoreCase);
    }
    static bool InsidePanelRange(Renderer r,Matrix4x4 view,float far) {
        // The clip plane tests axial depth. A radius about the eye rejects
        // long cabins even when the entire windscreen is inside this view.
        var row=(view*r.localToWorldMatrix).GetRow(2);
        var b=r.localBounds; var e=b.extents;var c=b.center;
        float depth=-(row.x*c.x+row.y*c.y+row.z*c.z+row.w);
        float radius=Mathf.Abs(row.x)*e.x+Mathf.Abs(row.y)*e.y+Mathf.Abs(row.z)*e.z;
        return depth+radius<far-.01f;
    }
    void RestoreCanopy(ScriptableRenderContext context,Camera camera) {
        foreach(var r in hiddenFrames)
            if(r && r.shadowCastingMode==ShadowCastingMode.ShadowsOnly)r.shadowCastingMode=ShadowCastingMode.On;
        hiddenFrames.Clear();
    }
    void SeparateCanopy(ScriptableRenderContext context,Camera camera) {
        RestoreCanopy(context,camera);
        if(camera!=gameplayCamera || !Active || !NativePanelEnabled ||
           !cockpitView || !cockpitView.isActiveAndEnabled || !CameraStateManager.i)return;
        var plane=CameraStateManager.i.followingUnit as Aircraft;
        if(!plane || !(CameraStateManager.i.currentState is CameraCockpitState) || !plane.cockpit)return;
        var root=plane.cockpit.transform;
        if(cachedCockpit!=root) {
            cachedCockpit=root;
            int layer=LayerMask.NameToLayer("CockpitAndExternal");
            canopyFrames.Clear();
            Renderer frontCabin=null;
            // Separate seats and hinged frames can be distinct part roots.
            // Only visit this aircraft, once per cockpit change.
            var parts=plane.GetAllParts();
            if(parts!=null)foreach(var part in parts) {
                if(!part)continue;
                part.GetComponentsInChildren<Renderer>(true,candidates);
                foreach(var r in candidates) {
                    if(!r || r.gameObject.layer!=layer || canopyFrames.Contains(r))continue;
                    string name=r.name;
                    if(CabinStructure(name))
                        canopyFrames.Add(r);
                    else if(name.Equals("cockpit_F",StringComparison.OrdinalIgnoreCase))
                        frontCabin=r;
                }
            }
            // Some single-piece cabins use the pilot station mesh itself.
            // Do not remove a tandem aircraft's hull under its separate frame.
            if(canopyFrames.Count==0 && frontCabin)canopyFrames.Add(frontCabin);
            candidates.Clear();
        }
        canopyDraws=0;
        float range=cockpitView.farClipPlane;
        var view=cockpitView.worldToCameraMatrix;
        foreach(var r in canopyFrames) {
            if(!r || !r.enabled || !r.gameObject.activeInHierarchy || r.shadowCastingMode!=ShadowCastingMode.On ||
               (cockpitView.cullingMask & (1<<r.gameObject.layer))==0 ||
               !InsidePanelRange(r,view,range))continue;
            hiddenFrames.Add(r);
            r.shadowCastingMode=ShadowCastingMode.ShadowsOnly;
            canopyDraws++;
        }
    }
    void RenderStart(ScriptableRenderContext ctx,List<Camera> cams) {
        // Create the proxy early, but leave boot, menu and loading cameras alone.
        if(!gameplayCamera || !gameplayCamera.isActiveAndEnabled) {
            foreach(var c in cams)if(Scene(c) && c.name=="Main Camera"){gameplayCamera=c;break;}
        }
        int frame=Time.frameCount;
        if(vulkan || state!=1 || lastSubmitFrame==frame || Count==0 || reflexFrame!=frame) return;
        lastSubmitFrame=frame;
        Marker(frame,1); Marker(frame,2);
    }
    void UpdateRates() {
        double now=Time.realtimeSinceStartupAsDouble;
        int mode=Count;
        bool reset=rateStart==0 || rateMode!=mode || rateQuality!=ActiveQuality;
        double elapsed=now-rateStart;
        if(!reset && elapsed<1) return;
        ulong total=vulkan?vkTotal:TotalPresents();
        ulong generated=vulkan?vkGenerated:usingFsr?0:TotalGenerated();
        if(reset || elapsed>3) fpsText="";
        else {
            double rendered=(Time.frameCount-rateFrame)/elapsed;
            fpsText="Game  "+rendered.ToString("F0")+" FPS";
            if(mode!=0 && vulkan && generated>=rateGenerated)
                fpsText+="    FSR  "+((generated-rateGenerated)/elapsed).ToString("F0")+" dispatches/s";
            if(mode!=0 && !vulkan && !usingFsr)fpsText+="    Generated  "+((generated-rateGenerated)/elapsed).ToString("F0")+" FPS";
            if(mode!=0 && (!vulkan || total>=ratePresents)) fpsText+=(vulkan?"    Vulkan  ":usingFsr?"    DXGI  ":"    Streamline  ")+((total-ratePresents)/elapsed).ToString("F0")+" presents/s";
        }
        rateStart=now;rateFrame=Time.frameCount;ratePresents=total;rateGenerated=generated;rateMode=mode;rateQuality=ActiveQuality;
    }
    void OnGUI() {
        if(fpsOverlay!=null && fpsOverlay.Value && fpsText.Length>0)
            GUI.Box(new Rect(12,12,485,26),fpsText);
        if(vulkan || callback==IntPtr.Zero || monitor==null || monitor.Value==ViewMode.Off || (nativeMenu && nativeMenu.isActiveAndEnabled))return;
        if(Time.realtimeSinceStartupAsDouble>=nextStats) {
            nextStats=Time.realtimeSinceStartupAsDouble+.25;
            var model=forceSecondGen.Value || ActiveQuality==Quality.Performance?"M":"K";
            if(ActiveQuality==Quality.UltraPerformance)model="L";
            string mode=ActiveQuality==Quality.Off?"Native":FsrScaling?"FSR "+ActiveQuality:"DLSS "+ActiveQuality+" / requested "+model;
            diagnosticText=SystemInfo.graphicsDeviceName+"  "+(LocalMemoryUsage()>>20)+" MiB    "+mode+"    "+monitor.Value+"\n"+
                (resolved<Time.frameCount-1?(lowBase?"Low render rate — FG paused":"Waiting for active scene"):
                 frame.w+" x "+frame.h+" to "+frame.ow+" x "+frame.oh+"    jitter "+frame.jx.ToString("F2")+", "+frame.jy.ToString("F2")+" px")+
                "\n"+(ActiveQuality!=Quality.Off && !FsrScaling?"Auto exposure / pre-exposure 1    ":"")+
                "Resets "+resets+" (frame "+lastReset+")    FG "+(lowBase?"paused":Count==0?"off":presented+" presents")+
                (nativeFrame>=Time.frameCount-1?"    Cabin "+canopyDraws+" parts":"");
        }
        GUI.Box(new Rect(12,44,500,64),diagnosticText);
        if(resolved!=Time.frameCount || disabled)return;
        Texture thumbnail=VisualBuffer?diagnostic:monitor.Value==ViewMode.Hudless && hudCaptureFrame==resolved?hudless:
            monitor.Value==ViewMode.UI && !usingFsr && presented>0 && hudCaptureFrame==resolved?ui:null;
        if(thumbnail)GUI.DrawTexture(new Rect(12,110,500,500f*thumbnail.height/thumbnail.width),thumbnail,ScaleMode.ScaleToFit,false);
    }
    void OnDestroy() {
        if(earlyReflex) SetReflexLoop(false);

        if(!vulkan && callback!=IntPtr.Zero) ReleaseReflexInput();
        RenderPipelineManager.beginContextRendering-=RenderStart;
        RenderPipelineManager.beginCameraRendering-=SeparateCanopy;
        RenderPipelineManager.endCameraRendering-=RestoreCanopy;
        RestoreCanopy(default(ScriptableRenderContext),null);
        if(!vulkan && callback!=IntPtr.Zero) Issue(4,IntPtr.Zero);
        if(patches!=null) patches.UnpatchSelf();
        if(menuHooks!=null) menuHooks.UnpatchSelf();
        Release(); self=null;
    }
}
