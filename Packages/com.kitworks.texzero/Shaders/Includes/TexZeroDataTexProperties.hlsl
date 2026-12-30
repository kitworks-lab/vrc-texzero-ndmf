#ifndef TEXZERO_DATATEX_PROPERTIES_INCLUDED
#define TEXZERO_DATATEX_PROPERTIES_INCLUDED

// Ensure vertex color (for baked _OutlineWidthMask) and TEXCOORD3 (for UV3 repack fallback) are always available
#define LIL_REQUIRE_APP_COLOR
#define LIL_REQUIRE_APP_TEXCOORD3

// Explicit serializable properties (NO SetVectorArray / SetFloatArray)
// NOTE: Texture2D _TZ_DataTex is declared outside UnityPerMaterial cbuffer in TexZeroDataTexCommon.hlsl!
#define LIL_CUSTOM_PROPERTIES \
    float4 _TZ_DT_Cfg0; \
    float4 _TZ_DT_UvCrop; \
    float4 _TZ_DT_Main0; \
    float4 _TZ_DT_Main1; \
    float4 _TZ_DT_Main2; \
    float4 _TZ_DT_MainAlpha; \
    float4 _TZ_DT_SecAlpha; \
    float4 _TZ_DT_SecBump0; \
    float4 _TZ_DT_SecBump1; \
    float4 _TZ_DT_SecEmi; \
    float4 _TZ_DT_SecEmiMask; \
    float4 _TZ_DT_SecShadStr; \
    float4 _TZ_DT_SecShadCol; \
    float4 _TZ_DT_SecOlw; \
    float4 _TZ_DT_SecRim; \
    float4 _TZ_DT_SecMatCap; \
    float4 _TZ_DT_SecBacklight; \
    float _TZ_AntiMosaicStrength; \
    float _TZ_SuperResMode; \
    float _TZ_SuperResStrength; \
    float _TZ_MicroNormalStrength; \
    float _TZ_ProcDetailMode; \
    float _TZ_ProcDetailStrength; \
    float4 _TZ_MicroDetailParams; \
    float _TZ_CrispVersion; \
    float _TZ_CrispEdgeStrength; \
    float _TZ_CrispEdgeThreshold; \
    float _TZ_RuntimeLodOpt;

#endif
