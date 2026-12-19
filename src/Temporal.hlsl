// URP stores a previous-to-current UV delta. Both textures have been copied
// into DXGI orientation, so the backward lookup negates X only. Velocity is
// normalized, not measured in input pixels. Zero is a valid object vector.
Texture2D<float> worldDepth : register(t0);
Texture2D<float2> worldMotion : register(t1);
Texture2D<float> cockpitDepth : register(t2);
Texture2D<float2> cockpitMotion : register(t3);
RWTexture2D<float> mergedDepth : register(u0);
RWTexture2D<float2> backwardMotion : register(u1);
RWTexture2D<float2> worldBackward : register(u2);
RWTexture2D<float4> diagnostic : register(u3);
cbuffer Camera : register(b0) {
    row_major float4x4 clipToPrevious;
    uint2 size;
    uint resetHistory;
    uint hasCockpit;
    float4 planes; // world near/far, cockpit near/far
    uint diagnosticMode;
};

[numthreads(8,8,1)]
void TemporalInputs(uint3 id:SV_DispatchThreadID) {
    if(any(id.xy>=size)) return;
    int2 p=id.xy;
    float2 uv=(p+0.5)/size;
    float depth=worldDepth[p];
    float2 motion=worldMotion[p]*float2(-1,1);
    // Rare non-finite samples cannot be used as UVs. Use depth reprojection
    // for that pixel only. The motion monitor flags these locations in red.
    bool invalid=!all(isfinite(motion));
    if(invalid) {
        float4 prev=mul(float4(uv*float2(2,-2)+float2(-1,1),depth,1),clipToPrevious);
        motion=prev.w>1e-6 ? prev.xy/prev.w*float2(.5,-.5)+.5-uv : 0;
    }
    if(resetHistory) motion=0;
    float frontDepth=hasCockpit ? cockpitDepth[p] : 0;
    // This overlay clears reversed depth to zero. Glass without a depth
    // write retains the background velocity. Dark geometry still has depth.
    bool cockpit=frontDepth>0;
    if(hasCockpit>=2)worldBackward[p]=motion;
    if(cockpit) {
        float z=planes.z*planes.w/(planes.z+frontDepth*(planes.w-planes.z));
        depth=saturate((planes.x*planes.y/max(z,planes.x)-planes.x)/(planes.y-planes.x));
        float2 local=cockpitMotion[p]*float2(-1,1);
        invalid=!all(isfinite(local));
        // No physical mapping between cockpit view space and the world
        // projection is assumed. Reject an undefined local history lookup.
        motion=resetHistory || invalid ? 0 : local;
    }
    mergedDepth[p]=depth;
    backwardMotion[p]=motion;
    if(diagnosticMode==1) {
        float2 pixels=motion*size;
        diagnostic[p]=invalid ? float4(1,0,0,1) :
            float4(saturate(.5+pixels/40),saturate(length(pixels)/20),1);
    } else if(diagnosticMode==2) {
        float z=planes.x*planes.y/(planes.x+depth*(planes.y-planes.x));
        float intensity=saturate(1-log2(z/planes.x)/log2(planes.y/planes.x));
        diagnostic[p]=float4(intensity.xxx,1);
    }
}
