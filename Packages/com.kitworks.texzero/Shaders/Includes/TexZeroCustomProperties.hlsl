#ifndef TEXZERO_CUSTOM_PROPERTIES_INCLUDED
#define TEXZERO_CUSTOM_PROPERTIES_INCLUDED

// Ensure vertex color is always passed from mesh appdata -> v2f for VertexColorBake mode
#define LIL_REQUIRE_APP_COLOR
#define LIL_CUSTOM_V2F_MEMBER(id0,id1,id2,id3,id4,id5,id6,id7) float4 tzVertColor : TEXCOORD##id0;
#define LIL_CUSTOM_VERT_COPY LIL_V2F_OUT_BASE.tzVertColor = input.color;

// Explicit serializable properties (NO SetVectorArray / SetFloatArray)
// Unity ShaderLab Float/Int properties upload as IEEE-754 float to constant buffers.
#define LIL_CUSTOM_PROPERTIES \
    float _TZ_Mode; \
    float _TZ_Flags; \
    float _TZ_ParamCount; \
    float4 _TZ_SolidColor; \
    float4 _TZ_BaseColor; \
    float4 _TZ_P0;  float4 _TZ_P1;  float4 _TZ_P2;  float4 _TZ_P3; \
    float4 _TZ_P4;  float4 _TZ_P5;  float4 _TZ_P6;  float4 _TZ_P7; \
    float4 _TZ_P8;  float4 _TZ_P9;  float4 _TZ_P10; float4 _TZ_P11; \
    float4 _TZ_P12; float4 _TZ_P13; float4 _TZ_P14; float4 _TZ_P15; \
    float4 _TZ_P16; float4 _TZ_P17; float4 _TZ_P18; float4 _TZ_P19; \
    float4 _TZ_P20; float4 _TZ_P21; float4 _TZ_P22; float4 _TZ_P23; \
    float4 _TZ_P24; float4 _TZ_P25; float4 _TZ_P26; float4 _TZ_P27; \
    float4 _TZ_P28; float4 _TZ_P29; float4 _TZ_P30; float4 _TZ_P31; \
    float4 _TZ_P32; float4 _TZ_P33; float4 _TZ_P34; float4 _TZ_P35; \
    float4 _TZ_P36; float4 _TZ_P37; float4 _TZ_P38; float4 _TZ_P39; \
    float4 _TZ_P40; float4 _TZ_P41; float4 _TZ_P42; float4 _TZ_P43; \
    float4 _TZ_P44; float4 _TZ_P45; float4 _TZ_P46; float4 _TZ_P47; \
    float4 _TZ_P48; float4 _TZ_P49; float4 _TZ_P50; float4 _TZ_P51; \
    float4 _TZ_P52; float4 _TZ_P53; float4 _TZ_P54; float4 _TZ_P55; \
    float4 _TZ_P56; float4 _TZ_P57; float4 _TZ_P58; float4 _TZ_P59; \
    float4 _TZ_P60; float4 _TZ_P61; float4 _TZ_P62; float4 _TZ_P63; \
    float4 _MainTex_TexelSize; \
    float _TZ_CrispVersion; \
    float _TZ_CrispEdgeStrength; \
    float _TZ_CrispEdgeThreshold; \
    float _TZ_RcasStrength; \
    float _TZ_MicroNormalStrength; \
    float _TZ_ProcDetailMode; \
    float _TZ_ProcDetailStrength; \
    float4 _TZ_MicroDetailParams;

#endif
