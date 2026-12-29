Shader "TexZero/lilToonTransparentOutline"
{
    Properties
    {
        // Base
        [lilToggle] _Invisible ("sInvisible", Int) = 0
        _AsUnlit ("sAsUnlit", Range(0, 1)) = 0
        _Cutoff ("sCutoff", Range(-0.001,1.001)) = 0.5
        _SubpassCutoff ("sSubpassCutoff", Range(0,1)) = 0.5
        [lilToggle] _FlipNormal ("sFlipBackfaceNormal", Int) = 0
        [lilToggle] _ShiftBackfaceUV ("sShiftBackfaceUV", Int) = 0
        _BackfaceForceShadow ("sBackfaceForceShadow", Range(0,1)) = 0
        [lilHDR] _BackfaceColor ("sColor", Color) = (0,0,0,0)
        _VertexLightStrength ("sVertexLightStrength", Range(0,1)) = 0
        _LightMinLimit ("sLightMinLimit", Range(0,1)) = 0.05
        _LightMaxLimit ("sLightMaxLimit", Range(0,10)) = 1
        _BeforeExposureLimit ("sBeforeExposureLimit", Float) = 10000
        _MonochromeLighting ("sMonochromeLighting", Range(0,1)) = 0
        _AlphaBoostFA ("sAlphaBoostFA", Range(1,100)) = 10
        _lilDirectionalLightStrength ("sDirectionalLightStrength", Range(0,1)) = 1
        [lilVec3B] _LightDirectionOverride ("sLightDirectionOverrides", Vector) = (0.001,0.002,0.001,0)
        _AAStrength ("sAAShading", Range(0, 1)) = 1
        // Main
        [lilHDR] [MainColor] _Color ("sColor", Color) = (1,1,1,1)
        [MainTexture] _MainTex ("Texture", 2D) = "white" {}
        [lilUVAnim] _MainTex_ScrollRotate ("sScrollRotates", Vector) = (0,0,0,0)
        [lilHSVG] _MainTexHSVG ("sHSVGs", Vector) = (0,1,1,1)
        _MainGradationStrength ("Gradation Strength", Range(0, 1)) = 0
        [NoScaleOffset] _MainGradationTex ("Gradation Map", 2D) = "white" {}
        [NoScaleOffset] _MainColorAdjustMask ("Adjust Mask", 2D) = "white" {}
        // Main2nd
        [lilToggleLeft] _UseMain2ndTex ("sMainColor2nd", Int) = 0
        [lilHDR] _Color2nd ("sColor", Color) = (1,1,1,1)
        _Main2ndTex ("Texture", 2D) = "white" {}
        [lilAngle] _Main2ndTexAngle ("sAngle", Float) = 0
        [lilUVAnim] _Main2ndTex_ScrollRotate ("sScrollRotates", Vector) = (0,0,0,0)
        [lilEnum] _Main2ndTex_UVMode ("UV Mode|UV0|UV1|UV2|UV3|MatCap", Int) = 0
        [lilEnum] _Main2ndTex_Cull ("sCullModes", Int) = 0
        [lilDecalAnim] _Main2ndTexDecalAnimation ("sDecalAnimations", Vector) = (1,1,1,30)
        [lilDecalSub] _Main2ndTexDecalSubParam ("sDecalSubParams", Vector) = (1,1,0,1)
        [lilToggle] _Main2ndTexIsDecal ("sAsDecal", Int) = 0
        [lilToggle] _Main2ndTexIsLeftOnly ("Left Only", Int) = 0
        [lilToggle] _Main2ndTexIsRightOnly ("Right Only", Int) = 0
        [lilToggle] _Main2ndTexShouldCopy ("Copy", Int) = 0
        [lilToggle] _Main2ndTexShouldFlipMirror ("Flip Mirror", Int) = 0
        [lilToggle] _Main2ndTexShouldFlipCopy ("Flip Copy", Int) = 0
        [lilToggle] _Main2ndTexIsMSDF ("sAsMSDF", Int) = 0
        [NoScaleOffset] _Main2ndBlendMask ("Mask", 2D) = "white" {}
        [lilEnum] _Main2ndTexBlendMode ("sBlendModes", Int) = 0
        [lilEnum] _Main2ndTexAlphaMode ("sAlphaModes", Int) = 0
        _Main2ndEnableLighting ("sEnableLighting", Range(0, 1)) = 1
        _Main2ndDissolveMask ("Dissolve Mask", 2D) = "white" {}
        _Main2ndDissolveNoiseMask ("Dissolve Noise Mask", 2D) = "gray" {}
        [lilUVAnim] _Main2ndDissolveNoiseMask_ScrollRotate ("Scroll", Vector) = (0,0,0,0)
        _Main2ndDissolveNoiseStrength ("Dissolve Noise Strength", Float) = 0.1
        [lilHDR] _Main2ndDissolveColor ("sColor", Color) = (1,1,1,1)
        [lilDissolve] _Main2ndDissolveParams ("sDissolveParams", Vector) = (0,0,0.5,0.1)
        [lilDissolveP] _Main2ndDissolvePos ("Dissolve Position", Vector) = (0,0,0,0)
        [lilFFFB] _Main2ndDistanceFade ("sDistanceFadeSettings", Vector) = (0.1,0.01,0,0)
        // Main3rd
        [lilToggleLeft] _UseMain3rdTex ("sMainColor3rd", Int) = 0
        [lilHDR] _Color3rd ("sColor", Color) = (1,1,1,1)
        _Main3rdTex ("Texture", 2D) = "white" {}
        [lilAngle] _Main3rdTexAngle ("sAngle", Float) = 0
        [lilUVAnim] _Main3rdTex_ScrollRotate ("sScrollRotates", Vector) = (0,0,0,0)
        [lilEnum] _Main3rdTex_UVMode ("UV Mode|UV0|UV1|UV2|UV3|MatCap", Int) = 0
        [lilEnum] _Main3rdTex_Cull ("sCullModes", Int) = 0
        [lilDecalAnim] _Main3rdTexDecalAnimation ("sDecalAnimations", Vector) = (1,1,1,30)
        [lilDecalSub] _Main3rdTexDecalSubParam ("sDecalSubParams", Vector) = (1,1,0,1)
        [lilToggle] _Main3rdTexIsDecal ("sAsDecal", Int) = 0
        [lilToggle] _Main3rdTexIsLeftOnly ("Left Only", Int) = 0
        [lilToggle] _Main3rdTexIsRightOnly ("Right Only", Int) = 0
        [lilToggle] _Main3rdTexShouldCopy ("Copy", Int) = 0
        [lilToggle] _Main3rdTexShouldFlipMirror ("Flip Mirror", Int) = 0
        [lilToggle] _Main3rdTexShouldFlipCopy ("Flip Copy", Int) = 0
        [lilToggle] _Main3rdTexIsMSDF ("sAsMSDF", Int) = 0
        [NoScaleOffset] _Main3rdBlendMask ("Mask", 2D) = "white" {}
        [lilEnum] _Main3rdTexBlendMode ("sBlendModes", Int) = 0
        [lilEnum] _Main3rdTexAlphaMode ("sAlphaModes", Int) = 0
        _Main3rdEnableLighting ("sEnableLighting", Range(0, 1)) = 1
        _Main3rdDissolveMask ("Dissolve Mask", 2D) = "white" {}
        _Main3rdDissolveNoiseMask ("Dissolve Noise Mask", 2D) = "gray" {}
        [lilUVAnim] _Main3rdDissolveNoiseMask_ScrollRotate ("Scroll", Vector) = (0,0,0,0)
        _Main3rdDissolveNoiseStrength ("Dissolve Noise Strength", Float) = 0.1
        [lilHDR] _Main3rdDissolveColor ("sColor", Color) = (1,1,1,1)
        [lilDissolve] _Main3rdDissolveParams ("sDissolveParams", Vector) = (0,0,0.5,0.1)
        [lilDissolveP] _Main3rdDissolvePos ("Dissolve Position", Vector) = (0,0,0,0)
        [lilFFFB] _Main3rdDistanceFade ("sDistanceFadeSettings", Vector) = (0.1,0.01,0,0)
        // Alpha Mask
        [lilEnumLabel] _AlphaMaskMode ("sAlphaMaskModes", Int) = 0
        _AlphaMask ("AlphaMask", 2D) = "white" {}
        _AlphaMaskScale ("Scale", Float) = 1
        _AlphaMaskValue ("Offset", Float) = 0
        // NormalMap
        [lilToggleLeft] _UseBumpMap ("sNormalMap", Int) = 0
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Scale", Range(-10,10)) = 1
        // NormalMap 2nd
        [lilToggleLeft] _UseBump2ndMap ("sNormalMap2nd", Int) = 0
        [Normal] _Bump2ndMap ("Normal Map", 2D) = "bump" {}
        [lilEnum] _Bump2ndMap_UVMode ("UV Mode|UV0|UV1|UV2|UV3", Int) = 0
        _Bump2ndScale ("Scale", Range(-10,10)) = 1
        [NoScaleOffset] _Bump2ndScaleMask ("Mask", 2D) = "white" {}
        // Shadow
        [lilToggleLeft] _UseShadow ("sShadow", Int) = 0
        _ShadowStrength ("sStrength", Range(0, 1)) = 1
        [NoScaleOffset] _ShadowStrengthMask ("sStrength", 2D) = "white" {}
        [lilLOD] _ShadowStrengthMaskLOD ("LOD", Range(0, 1)) = 0
        [NoScaleOffset] _ShadowBorderMask ("sBorder", 2D) = "white" {}
        [lilLOD] _ShadowBorderMaskLOD ("LOD", Range(0, 1)) = 0
        [NoScaleOffset] _ShadowBlurMask ("sBlur", 2D) = "white" {}
        [lilLOD] _ShadowBlurMaskLOD ("LOD", Range(0, 1)) = 0
        [lilFFFF] _ShadowAOShift ("1st Scale|1st Offset|2nd Scale|2nd Offset", Vector) = (1,0,1,0)
        [lilFF] _ShadowAOShift2 ("3rd Scale|3rd Offset", Vector) = (1,0,1,0)
        [lilToggle] _ShadowPostAO ("sIgnoreBorderProperties", Int) = 0
        [lilEnum] _ShadowColorType ("sShadowColorTypes", Int) = 0
        _ShadowColor ("Shadow Color", Color) = (0.82,0.76,0.85,1.0)
        [NoScaleOffset] _ShadowColorTex ("Shadow Color", 2D) = "black" {}
        _ShadowNormalStrength ("sNormalStrength", Range(0, 1)) = 1.0
        _ShadowBorder ("sBorder", Range(0, 1)) = 0.5
        _ShadowBlur ("sBlur", Range(0, 1)) = 0.1
        _ShadowReceive ("sReceiveShadow", Range(0, 1)) = 0
        _Shadow2ndColor ("2nd Color", Color) = (0.68,0.66,0.79,1)
        [NoScaleOffset] _Shadow2ndColorTex ("2nd Color", 2D) = "black" {}
        _Shadow2ndNormalStrength ("sNormalStrength", Range(0, 1)) = 1.0
        _Shadow2ndBorder ("sBorder", Range(0, 1)) = 0.15
        _Shadow2ndBlur ("sBlur", Range(0, 1)) = 0.1
        _Shadow2ndReceive ("sReceiveShadow", Range(0, 1)) = 0
        _Shadow3rdColor ("3rd Color", Color) = (0,0,0,0)
        [NoScaleOffset] _Shadow3rdColorTex ("3rd Color", 2D) = "black" {}
        _Shadow3rdNormalStrength ("sNormalStrength", Range(0, 1)) = 1.0
        _Shadow3rdBorder ("sBorder", Range(0, 1)) = 0.25
        _Shadow3rdBlur ("sBlur", Range(0, 1)) = 0.1
        _Shadow3rdReceive ("sReceiveShadow", Range(0, 1)) = 0
        _ShadowBorderColor ("sShadowBorderColor", Color) = (1,0.1,0,1)
        _ShadowBorderRange ("sShadowBorderRange", Range(0, 1)) = 0.08
        _ShadowMainStrength ("sContrast", Range(0, 1)) = 0
        _ShadowEnvStrength ("sShadowEnvStrength", Range(0, 1)) = 0
        [lilEnum] _ShadowMaskType ("sShadowMaskTypes", Int) = 0
        _ShadowFlatBorder ("sBorder", Range(-2, 2)) = 1
        _ShadowFlatBlur ("sBlur", Range(0.001, 2)) = 1
        // RimShade
        [lilToggleLeft] _UseRimShade ("RimShade", Int) = 0
        _RimShadeColor ("sColor", Color) = (0.5,0.5,0.5,1.0)
        [NoScaleOffset] _RimShadeMask ("Mask", 2D) = "white" {}
        _RimShadeNormalStrength ("sNormalStrength", Range(0, 1)) = 1.0
        _RimShadeBorder ("sBorder", Range(0, 1)) = 0.5
        _RimShadeBlur ("sBlur", Range(0, 1)) = 1.0
        _RimShadeFresnelPower ("sFresnelPower", Range(0.01, 50)) = 1.0
        // Backlight
        [lilToggleLeft] _UseBacklight ("sBacklight", Int) = 0
        [lilHDR] _BacklightColor ("sColor", Color) = (0.85,0.8,0.7,1.0)
        [NoScaleOffset] _BacklightColorTex ("Texture", 2D) = "white" {}
        _BacklightMainStrength ("sMainColorPower", Range(0, 1)) = 0
        _BacklightNormalStrength ("sNormalStrength", Range(0, 1)) = 1.0
        _BacklightBorder ("Border", Range(0, 1)) = 0.35
        _BacklightBlur ("sBlur", Range(0, 1)) = 0.05
        _BacklightDirectivity ("sDirectivity", Float) = 5.0
        _BacklightViewStrength ("sViewDirectionStrength", Range(0, 1)) = 1
        [lilToggle] _BacklightReceiveShadow ("sReceiveShadow", Int) = 1
        [lilToggle] _BacklightBackfaceMask ("sBackfaceMask", Int) = 1
        // Reflection
        [lilToggleLeft] _UseReflection ("sReflection", Int) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 1
        [NoScaleOffset] _SmoothnessTex ("Smoothness", 2D) = "white" {}
        [Gamma] _Metallic ("Metallic", Range(0, 1)) = 0
        [NoScaleOffset] _MetallicGlossMap ("Metallic", 2D) = "white" {}
        [Gamma] _Reflectance ("sReflectance", Range(0, 1)) = 0.04
        _GSAAStrength ("GSAA", Range(0, 1)) = 0
        [lilToggle] _ApplySpecular ("Apply Specular", Int) = 1
        [lilToggle] _ApplySpecularFA ("sMultiLightSpecular", Int) = 1
        [lilToggle] _SpecularToon ("Specular Toon", Int) = 1
        _SpecularNormalStrength ("sNormalStrength", Range(0, 1)) = 1.0
        _SpecularBorder ("sBorder", Range(0, 1)) = 0.5
        _SpecularBlur ("sBlur", Range(0, 1)) = 0.0
        [lilToggle] _ApplyReflection ("sApplyReflection", Int) = 0
        _ReflectionNormalStrength ("sNormalStrength", Range(0, 1)) = 1.0
        [lilHDR] _ReflectionColor ("sColor", Color) = (1,1,1,1)
        [NoScaleOffset] _ReflectionColorTex ("sColor", 2D) = "white" {}
        [lilToggle] _ReflectionApplyTransparency ("sApplyTransparency", Int) = 1
        [NoScaleOffset] _ReflectionCubeTex ("Cubemap Fallback", Cube) = "black" {}
        [lilHDR] _ReflectionCubeColor ("sColor", Color) = (0,0,0,1)
        [lilToggle] _ReflectionCubeOverride ("Override", Int) = 0
        _ReflectionCubeEnableLighting ("sEnableLighting+", Range(0, 1)) = 1
        [lilEnum] _ReflectionBlendMode ("sBlendModes", Int) = 1
        // MatCap
        [lilToggleLeft] _UseMatCap ("sMatCap", Int) = 0
        [lilHDR] _MatCapColor ("sColor", Color) = (1,1,1,1)
        _MatCapTex ("Texture", 2D) = "white" {}
        _MatCapMainStrength ("sMainColorPower", Range(0, 1)) = 0
        [lilVec2R] _MatCapBlendUV1 ("sBlendUV1", Vector) = (0,0,0,0)
        [lilToggle] _MatCapZRotCancel ("sMatCapZRotCancel", Int) = 1
        [lilToggle] _MatCapPerspective ("sFixPerspective", Int) = 1
        _MatCapVRParallaxStrength ("sVRParallaxStrength", Range(0, 1)) = 1
        _MatCapBlend ("Blend", Range(0, 1)) = 1
        [NoScaleOffset] _MatCapBlendMask ("Mask", 2D) = "white" {}
        _MatCapEnableLighting ("sEnableLighting", Range(0, 1)) = 1
        _MatCapShadowMask ("sShadowMask", Range(0, 1)) = 0
        [lilToggle] _MatCapBackfaceMask ("sBackfaceMask", Int) = 0
        _MatCapLod ("sBlur", Range(0, 10)) = 0
        [lilEnum] _MatCapBlendMode ("sBlendModes", Int) = 1
        [lilToggle] _MatCapApplyTransparency ("sApplyTransparency", Int) = 1
        _MatCapNormalStrength ("sNormalStrength", Range(0, 1)) = 1.0
        // MatCap 2nd
        [lilToggleLeft] _UseMatCap2nd ("sMatCap2nd", Int) = 0
        [lilHDR] _MatCap2ndColor ("sColor", Color) = (1,1,1,1)
        _MatCap2ndTex ("Texture", 2D) = "white" {}
        _MatCap2ndMainStrength ("sMainColorPower", Range(0, 1)) = 0
        [lilVec2R] _MatCap2ndBlendUV1 ("sBlendUV1", Vector) = (0,0,0,0)
        [lilToggle] _MatCap2ndZRotCancel ("sMatCapZRotCancel", Int) = 1
        [lilToggle] _MatCap2ndPerspective ("sFixPerspective", Int) = 1
        _MatCap2ndVRParallaxStrength ("sVRParallaxStrength", Range(0, 1)) = 1
        _MatCap2ndBlend ("Blend", Range(0, 1)) = 1
        [NoScaleOffset] _MatCap2ndBlendMask ("Mask", 2D) = "white" {}
        _MatCap2ndEnableLighting ("sEnableLighting", Range(0, 1)) = 1
        _MatCap2ndShadowMask ("sShadowMask", Range(0, 1)) = 0
        [lilToggle] _MatCap2ndBackfaceMask ("sBackfaceMask", Int) = 0
        _MatCap2ndLod ("sBlur", Range(0, 10)) = 0
        [lilEnum] _MatCap2ndBlendMode ("sBlendModes", Int) = 1
        [lilToggle] _MatCap2ndApplyTransparency ("sApplyTransparency", Int) = 1
        _MatCap2ndNormalStrength ("sNormalStrength", Range(0, 1)) = 1.0
        // Rim
        [lilToggleLeft] _UseRim ("sRimLight", Int) = 0
        [lilHDR] _RimColor ("sColor", Color) = (0.66,0.5,0.48,1)
        [NoScaleOffset] _RimColorTex ("Texture", 2D) = "white" {}
        _RimMainStrength ("sMainColorPower", Range(0, 1)) = 0
        _RimNormalStrength ("sNormalStrength", Range(0, 1)) = 1.0
        _RimBorder ("sBorder", Range(0, 1)) = 0.5
        _RimBlur ("sBlur", Range(0, 1)) = 0.65
        _RimFresnelPower ("sFresnelPower", Range(0.01, 50)) = 3.5
        _RimEnableLighting ("sEnableLighting", Range(0, 1)) = 1
        _RimShadowMask ("sShadowMask", Range(0, 1)) = 0.5
        [lilToggle] _RimBackfaceMask ("sBackfaceMask", Int) = 1
        _RimVRParallaxStrength ("sVRParallaxStrength", Range(0, 1)) = 1
        [lilToggle] _RimApplyTransparency ("sApplyTransparency", Int) = 1
        _RimDirStrength ("sRimLightDirection", Range(0, 1)) = 0
        _RimDirRange ("sRimDirectionRange", Range(-1, 1)) = 0
        _RimIndirRange ("sRimIndirectionRange", Range(-1, 1)) = 0
        [lilHDR] _RimIndirColor ("sColor", Color) = (1,1,1,1)
        _RimIndirBorder ("sBorder", Range(0, 1)) = 0.5
        _RimIndirBlur ("sBlur", Range(0, 1)) = 0.1
        [lilEnum] _RimBlendMode ("sBlendModes", Int) = 1
        // Glitter
        [lilToggleLeft] _UseGlitter ("sGlitter", Int) = 0
        [lilEnum] _GlitterUVMode ("UV Mode|UV0|UV1", Int) = 0
        [lilHDR] _GlitterColor ("sColor", Color) = (1,1,1,1)
        _GlitterColorTex ("Texture", 2D) = "white" {}
        [lilEnum] _GlitterColorTex_UVMode ("UV Mode|UV0|UV1|UV2|UV3", Int) = 0
        _GlitterMainStrength ("sMainColorPower", Range(0, 1)) = 0
        _GlitterNormalStrength ("sNormalStrength", Range(0, 1)) = 1.0
        _GlitterScaleRandomize ("sRandomize+ (Size)", Range(0, 1)) = 0
        [lilToggle] _GlitterApplyShape ("Shape", Int) = 0
        _GlitterShapeTex ("Texture", 2D) = "white" {}
        [lilVec2] _GlitterAtras ("Atras", Vector) = (1,1,0,0)
        [lilToggle] _GlitterAngleRandomize ("sRandomize+ (+sAngle+)", Int) = 0
        [lilGlitParam1] _GlitterParams1 ("Tiling|Particle Size|Contrast", Vector) = (256,256,0.16,50)
        [lilGlitParam2] _GlitterParams2 ("sGlitterParams2", Vector) = (0.25,0,0,0)
        _GlitterPostContrast ("sPostContrast", Float) = 1
        _GlitterSensitivity ("Sensitivity", Float) = 0.25
        _GlitterEnableLighting ("sEnableLighting", Range(0, 1)) = 1
        _GlitterShadowMask ("sShadowMask", Range(0, 1)) = 0
        [lilToggle] _GlitterBackfaceMask ("sBackfaceMask", Int) = 0
        [lilToggle] _GlitterApplyTransparency ("sApplyTransparency", Int) = 1
        _GlitterVRParallaxStrength ("sVRParallaxStrength", Range(0, 1)) = 0
        // Emission
        [lilToggleLeft] _UseEmission ("sEmission", Int) = 0
        [HDR][lilHDR] _EmissionColor ("sColor", Color) = (1,1,1,1)
        _EmissionMap ("Texture", 2D) = "white" {}
        [lilUVAnim] _EmissionMap_ScrollRotate ("sScrollRotates", Vector) = (0,0,0,0)
        [lilEnum] _EmissionMap_UVMode ("UV Mode", Int) = 0
        _EmissionMainStrength ("sMainColorPower", Range(0, 1)) = 0
        _EmissionBlend ("Blend", Range(0,1)) = 1
        _EmissionBlendMask ("Mask", 2D) = "white" {}
        [lilUVAnim] _EmissionBlendMask_ScrollRotate ("sScrollRotates", Vector) = (0,0,0,0)
        [lilEnum] _EmissionBlendMode ("sBlendModes", Int) = 1
        [lilBlink] _EmissionBlink ("sBlinkSettings", Vector) = (0,0,3.141593,0)
        [lilToggle] _EmissionUseGrad ("sGradation", Int) = 0
        [NoScaleOffset] _EmissionGradTex ("Gradation Texture", 2D) = "white" {}
        _EmissionGradSpeed ("Gradation Speed", Float) = 1
        _EmissionParallaxDepth ("sParallaxDepth", float) = 0
        _EmissionFluorescence ("sFluorescence", Range(0,1)) = 0
        // Emission 2nd
        [lilToggleLeft] _UseEmission2nd ("sEmission2nd", Int) = 0
        [HDR][lilHDR] _Emission2ndColor ("sColor", Color) = (1,1,1,1)
        _Emission2ndMap ("Texture", 2D) = "white" {}
        [lilUVAnim] _Emission2ndMap_ScrollRotate ("sScrollRotates", Vector) = (0,0,0,0)
        [lilEnum] _Emission2ndMap_UVMode ("UV Mode|UV0|UV1|UV2|UV3|Rim", Int) = 0
        _Emission2ndMainStrength ("sMainColorPower", Range(0, 1)) = 0
        _Emission2ndBlend ("Blend", Range(0,1)) = 1
        _Emission2ndBlendMask ("Mask", 2D) = "white" {}
        [lilUVAnim] _Emission2ndBlendMask_ScrollRotate ("sScrollRotates", Vector) = (0,0,0,0)
        [lilEnum] _Emission2ndBlendMode ("sBlendModes", Int) = 1
        [lilBlink] _Emission2ndBlink ("sBlinkSettings", Vector) = (0,0,3.141593,0)
        _Emission2ndParallaxDepth ("sParallaxDepth", float) = 0
        _Emission2ndFluorescence ("sFluorescence", Range(0,1)) = 0
        // AudioLink
        [lilToggleLeft] _UseAudioLink ("sAudioLink", Int) = 0
        [lilFRFR] _AudioLinkDefaultValue ("Strength|Blink Strength|Blink Speed|Blink Threshold", Vector) = (0.0,0.0,2.0,0.75)
        [lilEnum] _AudioLinkUVMode ("sAudioLinkUVModes", Int) = 1
        [lilALUVParams] _AudioLinkUVParams ("Scale|Offset|sAngle|Band|Bass|Low Mid|High Mid|Treble", Vector) = (0.25,0,0,0.125)
        [lilVec3] _AudioLinkStart ("sAudioLinkStartPosition", Vector) = (0.0,0.0,0.0,0.0)
        _AudioLinkMask ("Mask", 2D) = "blue" {}
        [lilUVAnim] _AudioLinkMask_ScrollRotate ("sScrollRotates", Vector) = (0,0,0,0)
        [lilEnum] _AudioLinkMask_UVMode ("UV Mode|UV0|UV1|UV2|UV3", Int) = 0
        [lilToggle] _AudioLink2Main2nd ("sMainColor2nd", Int) = 0
        [lilToggle] _AudioLink2Main3rd ("sMainColor3rd", Int) = 0
        [lilToggle] _AudioLink2Emission ("sEmission", Int) = 0
        [lilToggle] _AudioLink2EmissionGrad ("sEmission+sGradation", Int) = 0
        [lilToggle] _AudioLink2Emission2nd ("sEmission2nd", Int) = 0
        [lilToggle] _AudioLink2Emission2ndGrad ("sEmission2nd+sGradation", Int) = 0
        [lilToggle] _AudioLink2Vertex ("sVertex", Int) = 0
        [lilEnum] _AudioLinkVertexUVMode ("sAudioLinkVertexUVModes", Int) = 1
        [lilALUVParams] _AudioLinkVertexUVParams ("Scale|Offset|sAngle|Band|Bass|Low Mid|High Mid|Treble", Vector) = (0.25,0,0,0.125)
        [lilVec3] _AudioLinkVertexStart ("sAudioLinkStartPosition", Vector) = (0.0,0.0,0.0,0.0)
        [lilVec3Float] _AudioLinkVertexStrength ("sAudioLinkVertexStrengths", Vector) = (0.0,0.0,0.0,1.0)
        [lilToggle] _AudioLinkAsLocal ("sAudioLinkAsLocal", Int) = 0
        [NoScaleOffset] _AudioLinkLocalMap ("Local Map", 2D) = "black" {}
        [lilALLocal] _AudioLinkLocalMapParams ("sAudioLinkLocalMapParams", Vector) = (120,1,0,0)
        // Dissolve
        _DissolveMask ("Dissolve Mask", 2D) = "white" {}
        _DissolveNoiseMask ("Dissolve Noise Mask", 2D) = "gray" {}
        [lilUVAnim] _DissolveNoiseMask_ScrollRotate ("Scroll", Vector) = (0,0,0,0)
        _DissolveNoiseStrength ("Dissolve Noise Strength", Float) = 0.1
        [lilHDR] _DissolveColor ("sColor", Color) = (1,1,1,1)
        [lilDissolve] _DissolveParams ("sDissolveParamsModes", Vector) = (0,0,0.5,0.1)
        [lilDissolveP] _DissolvePos ("Dissolve Position", Vector) = (0,0,0,0)
        // Outline
        [lilHDR] _OutlineColor ("sColor", Color) = (0.6,0.56,0.73,1)
        _OutlineTex ("Texture", 2D) = "white" {}
        [lilUVAnim] _OutlineTex_ScrollRotate ("sScrollRotates", Vector) = (0,0,0,0)
        [lilHSVG] _OutlineTexHSVG ("sHSVGs", Vector) = (0,1,1,1)
        [lilHDR] _OutlineLitColor ("sColor", Color) = (1.0,0.2,0,0)
        [lilToggle] _OutlineLitApplyTex ("sColorFromMain", Int) = 0
        _OutlineLitScale ("Scale", Float) = 10
        _OutlineLitOffset ("Offset", Float) = -8
        [lilToggle] _OutlineLitShadowReceive ("sReceiveShadow", Int) = 0
        [lilOLWidth] _OutlineWidth ("Width", Range(0,1)) = 0.08
        [NoScaleOffset] _OutlineWidthMask ("Width", 2D) = "white" {}
        _OutlineFixWidth ("sFixWidth", Range(0,1)) = 0.5
        [lilEnum] _OutlineVertexR2Width ("sOutlineVertexColorUsages", Int) = 0
        [lilToggle] _OutlineDeleteMesh ("sDeleteMesh0", Int) = 0
        [NoScaleOffset][Normal] _OutlineVectorTex ("Vector", 2D) = "bump" {}
        [lilEnum] _OutlineVectorUVMode ("UV Mode", Int) = 0
        _OutlineVectorScale ("Vector scale", Range(-10,10)) = 1
        _OutlineEnableLighting ("sEnableLighting", Range(0, 1)) = 1
        _OutlineZBias ("Z Bias", Float) = 0
        [lilToggle] _OutlineDisableInVR ("sDisableInVR", Int) = 0
        // Advanced
        [HideInInspector] _lilToonVersion ("Version", Int) = 45
        [lilEnum] _Cull ("sCullModes", Int) = 2
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("sSrcBlendRGB", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("sDstBlendRGB", Int) = 10
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlendAlpha ("sSrcBlendAlpha", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlendAlpha ("sDstBlendAlpha", Int) = 10
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOp ("sBlendOpRGB", Int) = 0
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOpAlpha ("sBlendOpAlpha", Int) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlendFA ("sSrcBlendRGB", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlendFA ("sDstBlendRGB", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlendAlphaFA ("sSrcBlendAlpha", Int) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlendAlphaFA ("sDstBlendAlpha", Int) = 1
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOpFA ("sBlendOpRGB", Int) = 4
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOpAlphaFA ("sBlendOpAlpha", Int) = 4
        [lilToggle] _ZClip ("sZClip", Int) = 1
        [lilToggle] _ZWrite ("sZWrite", Int) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("sZTest", Int) = 4
        [IntRange] _StencilRef ("Ref", Range(0, 255)) = 0
        [IntRange] _StencilReadMask ("ReadMask", Range(0, 255)) = 255
        [IntRange] _StencilWriteMask ("WriteMask", Range(0, 255)) = 255
        [Enum(UnityEngine.Rendering.CompareFunction)] _StencilComp ("Comp", Float) = 8
        [Enum(UnityEngine.Rendering.StencilOp)] _StencilPass ("Pass", Float) = 0
        [Enum(UnityEngine.Rendering.StencilOp)] _StencilFail ("Fail", Float) = 0
        [Enum(UnityEngine.Rendering.StencilOp)] _StencilZFail ("ZFail", Float) = 0
        _OffsetFactor ("sOffsetFactor", Float) = 0
        _OffsetUnits ("sOffsetUnits", Float) = 0
        [lilColorMask] _ColorMask ("sColorMask", Int) = 15
        [lilToggle] _AlphaToMask ("sAlphaToMask", Int) = 0
        // Outline Advanced
        [lilEnum] _OutlineCull ("sCullModes", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineSrcBlend ("sSrcBlendRGB", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineDstBlend ("sDstBlendRGB", Int) = 10
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineSrcBlendAlpha ("sSrcBlendAlpha", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineDstBlendAlpha ("sDstBlendAlpha", Int) = 10
        [Enum(UnityEngine.Rendering.BlendOp)] _OutlineBlendOp ("sBlendOpRGB", Int) = 0
        [Enum(UnityEngine.Rendering.BlendOp)] _OutlineBlendOpAlpha ("sBlendOpAlpha", Int) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineSrcBlendFA ("sSrcBlendRGB", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineDstBlendFA ("sDstBlendRGB", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineSrcBlendAlphaFA ("sSrcBlendAlpha", Int) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineDstBlendAlphaFA ("sDstBlendAlpha", Int) = 1
        [Enum(UnityEngine.Rendering.BlendOp)] _OutlineBlendOpFA ("sBlendOpRGB", Int) = 4
        [Enum(UnityEngine.Rendering.BlendOp)] _OutlineBlendOpAlphaFA ("sBlendOpAlpha", Int) = 4
        [lilToggle] _OutlineZClip ("sZClip", Int) = 1
        [lilToggle] _OutlineZWrite ("sZWrite", Int) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _OutlineZTest ("sZTest", Int) = 2
        [IntRange] _OutlineStencilRef ("Ref", Range(0, 255)) = 0
        [IntRange] _OutlineStencilReadMask ("ReadMask", Range(0, 255)) = 255
        [IntRange] _OutlineStencilWriteMask ("WriteMask", Range(0, 255)) = 255
        [Enum(UnityEngine.Rendering.CompareFunction)] _OutlineStencilComp ("Comp", Float) = 8
        [Enum(UnityEngine.Rendering.StencilOp)] _OutlineStencilPass ("Pass", Float) = 0
        [Enum(UnityEngine.Rendering.StencilOp)] _OutlineStencilFail ("Fail", Float) = 0
        [Enum(UnityEngine.Rendering.StencilOp)] _OutlineStencilZFail ("ZFail", Float) = 0
        _OutlineOffsetFactor ("sOffsetFactor", Float) = 0
        _OutlineOffsetUnits ("sOffsetUnits", Float) = 0
        [lilColorMask] _OutlineColorMask ("sColorMask", Int) = 15
        [lilToggle] _OutlineAlphaToMask ("sAlphaToMask", Int) = 0
        //----------------------------------------------------------------------------------------------------------------------
        // TexZero Serializable Parameters (Explicit Properties, NO SetVectorArray)
        [HideInInspector] _TZ_Mode                  ("TexZero Mode", Float) = 0
        [HideInInspector] _TZ_Flags                 ("TexZero Flags", Float) = 0
        [HideInInspector] _TZ_ParamCount            ("TexZero Param Count", Float) = 0
        [HideInInspector] _TZ_SolidColor            ("TexZero Solid Color", Color) = (1,1,1,1)
        [HideInInspector] _TZ_BaseColor             ("TexZero Base Color", Vector) = (0.5,0.5,0.5,1)
        [HideInInspector] _TZ_P0 ("P0", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P1 ("P1", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P2 ("P2", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P3 ("P3", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P4 ("P4", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P5 ("P5", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P6 ("P6", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P7 ("P7", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P8 ("P8", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P9 ("P9", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P10 ("P10", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P11 ("P11", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P12 ("P12", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P13 ("P13", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P14 ("P14", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P15 ("P15", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P16 ("P16", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P17 ("P17", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P18 ("P18", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P19 ("P19", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P20 ("P20", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P21 ("P21", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P22 ("P22", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P23 ("P23", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P24 ("P24", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P25 ("P25", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P26 ("P26", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P27 ("P27", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P28 ("P28", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P29 ("P29", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P30 ("P30", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P31 ("P31", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P32 ("P32", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P33 ("P33", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P34 ("P34", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P35 ("P35", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P36 ("P36", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P37 ("P37", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P38 ("P38", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P39 ("P39", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P40 ("P40", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P41 ("P41", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P42 ("P42", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P43 ("P43", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P44 ("P44", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P45 ("P45", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P46 ("P46", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P47 ("P47", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P48 ("P48", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P49 ("P49", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P50 ("P50", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P51 ("P51", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P52 ("P52", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P53 ("P53", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P54 ("P54", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P55 ("P55", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P56 ("P56", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P57 ("P57", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P58 ("P58", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P59 ("P59", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P60 ("P60", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P61 ("P61", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P62 ("P62", Vector) = (0,0,0,0)
        [HideInInspector] _TZ_P63 ("P63", Vector) = (0,0,0,0)
        // Phase 11: Standalone Tex2D CrispEdge Properties (0-Bake, Serializable)
        _TZ_CrispVersion          ("TexZero Crisp Version (0=v1, 1=v2)", Float) = 1
        _TZ_CrispEdgeStrength     ("TexZero Crisp Boundary Strength", Range(0, 1)) = 0.85
        _TZ_CrispEdgeThreshold    ("TexZero Crisp Color-Diff Threshold", Range(0.02, 0.50)) = 0.12
        _TZ_RcasStrength          ("TexZero 0-Fetch RCAS Strength", Range(0, 1)) = 0.0
        _TZ_MicroNormalStrength   ("TexZero Micro-Normal Strength", Range(0, 1)) = 0.0
        _TZ_ProcDetailMode        ("TexZero Procedural Detail Mode", Float) = 0
        _TZ_ProcDetailStrength    ("TexZero Procedural Detail Strength", Range(0, 1)) = 0.0
        _TZ_MicroDetailParams     ("TexZero Micro-Detail Params", Vector) = (0, 1, 96, 0.7)
    }

    HLSLINCLUDE
        #define LIL_RENDER 2
    ENDHLSL

    SubShader
    {
        Tags {"RenderType" = "Transparent" "Queue" = "Transparent"}
        HLSLINCLUDE
            #define LIL_FEATURE_ANIMATE_MAIN_UV
            #define LIL_FEATURE_MAIN_TONE_CORRECTION
            #define LIL_FEATURE_MAIN_GRADATION_MAP
            #define LIL_FEATURE_MainGradationTex
            #define LIL_FEATURE_MainColorAdjustMask
            #define LIL_FEATURE_DECAL
            #define LIL_FEATURE_ANIMATE_DECAL
            #define LIL_FEATURE_MAIN2ND
            #define LIL_FEATURE_Main2ndTex
            #define LIL_FEATURE_Main2ndBlendMask
            #define LIL_FEATURE_Main2ndDissolveMask
            #define LIL_FEATURE_Main2ndDissolveNoiseMask
            #define LIL_FEATURE_MAIN3RD
            #define LIL_FEATURE_Main3rdTex
            #define LIL_FEATURE_Main3rdBlendMask
            #define LIL_FEATURE_Main3rdDissolveMask
            #define LIL_FEATURE_Main3rdDissolveNoiseMask
            #define LIL_FEATURE_ALPHAMASK
            #define LIL_FEATURE_SHADOW
            #define LIL_FEATURE_RECEIVE_SHADOW
            #define LIL_FEATURE_SHADOW_3RD
            #define LIL_FEATURE_RIMSHADE
            #define LIL_FEATURE_EMISSION_1ST
            #define LIL_FEATURE_NORMAL_1ST
            #define LIL_FEATURE_REFLECTION
            #define LIL_FEATURE_MATCAP
            #define LIL_FEATURE_RIMLIGHT
            #define LIL_FEATURE_BACKLIGHT
            #define LIL_FEATURE_OUTLINE_TONE_CORRECTION
            #define LIL_FEATURE_OUTLINE_RECEIVE_SHADOW
            #define LIL_FEATURE_AlphaMask
            #define LIL_FEATURE_BumpMap
            #define LIL_FEATURE_ShadowBorderMask
            #define LIL_FEATURE_ShadowBlurMask
            #define LIL_FEATURE_ShadowStrengthMask
            #define LIL_FEATURE_ShadowColorTex
            #define LIL_FEATURE_Shadow2ndColorTex
            #define LIL_FEATURE_Shadow3rdColorTex
            #define LIL_FEATURE_RimShadeMask
            #define LIL_FEATURE_BacklightColorTex
            #define LIL_FEATURE_SmoothnessTex
            #define LIL_FEATURE_MetallicGlossMap
            #define LIL_FEATURE_ReflectionColorTex
            #define LIL_FEATURE_MatCapTex
            #define LIL_FEATURE_MatCapBlendMask
            #define LIL_FEATURE_RimColorTex
            #define LIL_FEATURE_EmissionMap
            #define LIL_FEATURE_EmissionBlendMask
            #define LIL_FEATURE_OutlineTex
            #define LIL_FEATURE_OutlineWidthMask
            #define LIL_FEATURE_ANIMATE_EMISSION_UV
            #define LIL_FEATURE_ANIMATE_EMISSION_MASK_UV
            #define LIL_FEATURE_ANIMATE_OUTLINE_UV
            #define LIL_FEATURE_NORMAL_2ND
            #define LIL_FEATURE_Bump2ndMap
            #define LIL_FEATURE_Bump2ndScaleMask
            #define LIL_FEATURE_MATCAP_2ND
            #define LIL_FEATURE_MatCap2ndTex
            #define LIL_FEATURE_MatCap2ndBlendMask
            #define LIL_FEATURE_EMISSION_2ND
            #define LIL_FEATURE_Emission2ndMap
            #define LIL_FEATURE_Emission2ndBlendMask
            #define LIL_FEATURE_LAYER_DISSOLVE
            #define LIL_FEATURE_DISSOLVE
            #define LIL_FEATURE_DissolveMask
            #define LIL_FEATURE_DissolveNoiseMask
            #define LIL_OPTIMIZE_APPLY_SHADOW_FA
            #define LIL_OPTIMIZE_USE_FORWARDADD
            #define LIL_OPTIMIZE_USE_VERTEXLIGHT
            #pragma target 3.5
            #pragma fragmentoption ARB_precision_hint_fastest
        ENDHLSL

        Pass
        {
            Name "FORWARD"
            Tags {"LightMode" = "ForwardBase"}
            Stencil
            {
                Ref [_StencilRef]
                ReadMask [_StencilReadMask]
                WriteMask [_StencilWriteMask]
                Comp [_StencilComp]
                Pass [_StencilPass]
                Fail [_StencilFail]
                ZFail [_StencilZFail]
            }
            Cull [_Cull]
            ZClip [_ZClip]
            ZWrite [_ZWrite]
            ZTest [_ZTest]
            ColorMask [_ColorMask]
            Offset [_OffsetFactor], [_OffsetUnits]
            BlendOp [_BlendOp], [_BlendOpAlpha]
            Blend [_SrcBlend] [_DstBlend], [_SrcBlendAlpha] [_DstBlendAlpha]
            AlphaToMask [_AlphaToMask]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase
            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2
            #pragma multi_compile_instancing
            #define LIL_PASS_FORWARD
            #define LIL_FEATURE_GLITTER
            #define LIL_FEATURE_GlitterColorTex
            #define LIL_FEATURE_GlitterShapeTex
            #define LIL_FEATURE_AUDIOLINK
            #define LIL_FEATURE_AUDIOLINK_VERTEX
            #define LIL_FEATURE_AUDIOLINK_LOCAL
            #define LIL_FEATURE_AudioLinkMask
            #define LIL_FEATURE_AudioLinkLocalMap
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomProperties.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl"
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomInsert.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_forward.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "FORWARD_OUTLINE"
            Tags {"LightMode" = "ForwardBase"}
            Stencil
            {
                Ref [_OutlineStencilRef]
                ReadMask [_OutlineStencilReadMask]
                WriteMask [_OutlineStencilWriteMask]
                Comp [_OutlineStencilComp]
                Pass [_OutlineStencilPass]
                Fail [_OutlineStencilFail]
                ZFail [_OutlineStencilZFail]
            }
            Cull [_OutlineCull]
            ZClip [_OutlineZClip]
            ZWrite [_OutlineZWrite]
            ZTest [_OutlineZTest]
            ColorMask [_OutlineColorMask]
            Offset [_OutlineOffsetFactor], [_OutlineOffsetUnits]
            BlendOp [_OutlineBlendOp], [_OutlineBlendOpAlpha]
            Blend [_OutlineSrcBlend] [_OutlineDstBlend], [_OutlineSrcBlendAlpha] [_OutlineDstBlendAlpha]
            AlphaToMask [_OutlineAlphaToMask]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase
            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2
            #pragma multi_compile_instancing
            #define LIL_PASS_FORWARD
            #define LIL_OUTLINE
            #define LIL_FEATURE_AUDIOLINK
            #define LIL_FEATURE_AUDIOLINK_VERTEX
            #define LIL_FEATURE_AUDIOLINK_LOCAL
            #define LIL_FEATURE_AudioLinkMask
            #define LIL_FEATURE_AudioLinkLocalMap
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomProperties.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl"
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomInsert.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_forward.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "FORWARD_ADD"
            Tags {"LightMode" = "ForwardAdd"}
            Stencil
            {
                Ref [_StencilRef]
                ReadMask [_StencilReadMask]
                WriteMask [_StencilWriteMask]
                Comp [_StencilComp]
                Pass [_StencilPass]
                Fail [_StencilFail]
                ZFail [_StencilZFail]
            }
            Cull [_Cull]
            ZClip [_ZClip]
            ZWrite Off
            ZTest LEqual
            ColorMask [_ColorMask]
            Offset [_OffsetFactor], [_OffsetUnits]
            BlendOp [_BlendOpFA], [_BlendOpAlphaFA]
            Blend [_SrcBlendFA] [_DstBlendFA], Zero One
            AlphaToMask [_AlphaToMask]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment POINT DIRECTIONAL SPOT POINT_COOKIE DIRECTIONAL_COOKIE
            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2
            #pragma multi_compile_instancing
            #define LIL_PASS_FORWARDADD
            #define LIL_FEATURE_GLITTER
            #define LIL_FEATURE_GlitterColorTex
            #define LIL_FEATURE_GlitterShapeTex
            #define LIL_FEATURE_AUDIOLINK
            #define LIL_FEATURE_AUDIOLINK_VERTEX
            #define LIL_FEATURE_AUDIOLINK_LOCAL
            #define LIL_FEATURE_AudioLinkMask
            #define LIL_FEATURE_AudioLinkLocalMap
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomProperties.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl"
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomInsert.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_forward.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "FORWARD_ADD_OUTLINE"
            Tags {"LightMode" = "ForwardAdd"}
            Stencil
            {
                Ref [_OutlineStencilRef]
                ReadMask [_OutlineStencilReadMask]
                WriteMask [_OutlineStencilWriteMask]
                Comp [_OutlineStencilComp]
                Pass [_OutlineStencilPass]
                Fail [_OutlineStencilFail]
                ZFail [_OutlineStencilZFail]
            }
            Cull [_OutlineCull]
            ZClip [_OutlineZClip]
            ZWrite Off
            ZTest LEqual
            ColorMask [_OutlineColorMask]
            Offset [_OutlineOffsetFactor], [_OutlineOffsetUnits]
            BlendOp [_OutlineBlendOpFA], [_OutlineBlendOpAlphaFA]
            Blend [_OutlineSrcBlendFA] [_OutlineDstBlendFA], Zero One
            AlphaToMask [_OutlineAlphaToMask]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment POINT DIRECTIONAL SPOT POINT_COOKIE DIRECTIONAL_COOKIE
            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2
            #pragma multi_compile_instancing
            #define LIL_PASS_FORWARDADD
            #define LIL_OUTLINE
            #define LIL_FEATURE_AUDIOLINK
            #define LIL_FEATURE_AUDIOLINK_VERTEX
            #define LIL_FEATURE_AUDIOLINK_LOCAL
            #define LIL_FEATURE_AudioLinkMask
            #define LIL_FEATURE_AudioLinkLocalMap
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomProperties.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl"
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomInsert.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_forward.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "SHADOW_CASTER"
            Tags {"LightMode" = "ShadowCaster"}
            Offset 1, 1
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_instancing
            #define LIL_PASS_SHADOWCASTER
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomProperties.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl"
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomInsert.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_shadowcaster.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "SHADOW_CASTER_OUTLINE"
            Tags {"LightMode" = "ShadowCaster"}
            Offset 1, 1
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_instancing
            #define LIL_PASS_SHADOWCASTER
            #define LIL_OUTLINE
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomProperties.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl"
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomInsert.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_shadowcaster.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "META"
            Tags {"LightMode" = "Meta"}
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature EDITOR_VISUALIZATION
            #define LIL_PASS_META
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomProperties.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl"
            #include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCustomInsert.hlsl"
            #include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_meta.hlsl"
            ENDHLSL
        }
    }

    Fallback "Unlit/Texture"
    CustomEditor "KitWorks.TexZero.Editor.TexZeroShaderInspector"
}