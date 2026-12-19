Texture2D<float4> resolvedScene : register(t0);
RWTexture2D<float4> finalScene : register(u0);
[numthreads(8,8,1)]
void Sharpen(uint3 id:SV_DispatchThreadID) {
    uint w,h; finalScene.GetDimensions(w,h); if(id.x>=w || id.y>=h)return;
    int2 p=id.xy;
    float4 base=resolvedScene[p];
    // Optional, bounded four-neighbor detail recovery in linear space.
    // Never sharpen the cockpit text or the overlay HUD.
    if(all(p>0) && all(p<int2(w,h)-1)) {
        float3 north=resolvedScene[p+int2(0,-1)].rgb, south=resolvedScene[p+int2(0,1)].rgb;
        float3 west=resolvedScene[p+int2(-1,0)].rgb, east=resolvedScene[p+int2(1,0)].rgb;
        float3 lo=min(base.rgb,min(min(north,south),min(east,west)));
        float3 hi=max(base.rgb,max(max(north,south),max(east,west)));
        float3 detail=base.rgb-.25*(north+south+east+west);
        base.rgb=clamp(base.rgb+detail*.14,lo,hi);
    }
    finalScene[p]=base;
}
