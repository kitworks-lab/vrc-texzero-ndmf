#ifndef TEXZERO_CRISP_COMMON_INCLUDED
#define TEXZERO_CRISP_COMMON_INCLUDED

// Shared Phase 10/11 Zero-Fetch CrispColorBoundary (v1 & v2), Quad RCAS, Quad MicroNormal,
// RNM Normal Blending, and Zero-Trig Parabolic Wave Micro-Detail.
// Pure HLSL (SM 3.5+ / SM 5.0+, 0 errors / 0 warnings on FXC D3D11).

float TexZeroCrispLuma(float3 rgb)
{
    return dot(rgb, float3(0.299, 0.587, 0.114));
}

float3 TexZeroBlendNormalRnm(float3 n1, float3 n2)
{
    float3 t = n1 + float3(0.0, 0.0, 1.0);
    float3 u = n2 * float3(-1.0, -1.0, 1.0);
    return normalize(t * dot(t, u) / max(t.z, 1e-4) - u);
}

// Zero-trig period-1 parabolic wave approximation (0 sin/cos -> pure frac/abs/mad)
float TexZeroFastSin01(float x)
{
    float t = frac(x) * 2.0 - 1.0;
    return -4.0 * t * (1.0 - abs(t));
}

void TexZeroFastSinCos01(float x, out float s, out float c)
{
    float t = frac(x) * 2.0 - 1.0;
    float at = abs(t);
    s = -4.0 * t * (1.0 - at);
    c = 2.0 * at - 1.0;
}

//--------------------------------------------------------------------------------------------------
// Phase 10 CrispColorBoundary v1: Color-Diff Gated H/V + 45-Degree Diagonal fwidth Edge Snap
//--------------------------------------------------------------------------------------------------
float3 TexZeroApplyCrispColorBoundaryV1(
    float3 colRgb,
    float3 c00, float3 c10, float3 c01, float3 c11,
    float tx, float ty, float fp,
    float strength, float threshold)
{
    float3 outCol = colRgb;
    float fpFade = saturate((1.35 - fp) * 2.2);
    float baseStr = saturate(strength) * fpFade;

    [branch] if (baseStr > 0.002)
    {
        float dH0 = length(c10 - c00);
        float dH1 = length(c11 - c01);
        float dV0 = length(c01 - c00);
        float dV1 = length(c11 - c10);
        float dDiagA = length(c11 - c00);
        float dDiagB = length(c01 - c10);
        float maxDiff = max(max(max(dH0, dH1), max(dV0, dV1)), max(dDiagA, dDiagB));

        float thr = clamp(threshold, 0.02, 0.50);
        float edgeGate = smoothstep(thr, thr * 2.2 + 0.04, maxDiff);
        float effCrisp = baseStr * edgeGate;

        [branch] if (effCrisp > 0.002)
        {
            float aaHalf = clamp(fp * 0.34, 0.030, 0.32);

            float hContrast = max(dH0, dH1);
            float vContrast = max(dV0, dV1);
            float hSnapW = smoothstep(thr * 0.80, thr * 2.0 + 0.03, hContrast);
            float vSnapW = smoothstep(thr * 0.80, thr * 2.0 + 0.03, vContrast);
            float txSnap = lerp(tx, smoothstep(0.5 - aaHalf, 0.5 + aaHalf, tx), hSnapW);
            float tySnap = lerp(ty, smoothstep(0.5 - aaHalf, 0.5 + aaHalf, ty), vSnapW);
            float3 cAxis = lerp(lerp(c00, c10, txSnap), lerp(c01, c11, txSnap), tySnap);

            float3 cDiag = cAxis;
            if (dDiagB < dDiagA)
            {
                float s = tx + ty - 1.0;
                float3 cBridge = lerp(c01, c10, saturate(0.5 + 0.5 * (tx - ty)));
                float w = smoothstep(0.5 - aaHalf, 0.5 + aaHalf, abs(s));
                cDiag = lerp(cBridge, (s >= 0.0) ? c11 : c00, w);
            }
            else
            {
                float s = tx - ty;
                float3 cBridge = lerp(c00, c11, saturate(0.5 * (tx + ty)));
                float w = smoothstep(0.5 - aaHalf, 0.5 + aaHalf, abs(s));
                cDiag = lerp(cBridge, (s >= 0.0) ? c10 : c01, w);
            }

            float diagDom = saturate((abs(dDiagA - dDiagB) - 0.12 * maxDiff) / max(0.35 * maxDiff, 1e-4));
            float3 cCrisp = lerp(cAxis, cDiag, diagDom);
            outCol = lerp(colRgb, cCrisp, effCrisp);
        }
    }
    return outCol;
}

//--------------------------------------------------------------------------------------------------
// Phase 11 CrispColorBoundary v2: Dual-Diagonal Subpixel Edge Snap + Continuous Arbitrary-Angle
// Contour Reconstruction + Thin Dark Lineart Contrast Guard (0 extra fetches, zero skin banding)
//--------------------------------------------------------------------------------------------------
float3 TexZeroApplyCrispColorBoundaryV2(
    float3 colRgb,
    float3 c00, float3 c10, float3 c01, float3 c11,
    float tx, float ty, float fp,
    float strength, float threshold)
{
    float3 outCol = colRgb;
    float fpFade = saturate((1.35 - fp) * 2.2);
    float baseStr = saturate(strength) * fpFade;

    [branch] if (baseStr > 0.002)
    {
        float thr = clamp(threshold, 0.02, 0.50);
        // Phase 21 Exact Bounding-Box Early-Out (0.0000 diff: maxDiff <= length(rgbMax - rgbMin) always!):
        // Skips all 6 sqrt() edge distances + entire Crisp v2 body on flat/smooth quads!
        float3 bbSpan = max(max(c00, c10), max(c01, c11)) - min(min(c00, c10), min(c01, c11));
        [branch] if (dot(bbSpan, bbSpan) > thr * thr)
        {
            float3 vH0 = c10 - c00, vH1 = c11 - c01;
            float3 vV0 = c01 - c00, vV1 = c11 - c10;
            float3 vDA = c11 - c00, vDB = c01 - c10;
            float dDA2 = dot(vDA, vDA);
            float dDB2 = dot(vDB, vDB);
            float maxDiffSq = max(max(max(dot(vH0, vH0), dot(vH1, vH1)), max(dot(vV0, vV0), dot(vV1, vV1))), max(dDA2, dDB2));
            float maxDiff = sqrt(maxDiffSq);
            float edgeGate = smoothstep(thr, thr * 2.2 + 0.04, maxDiff);
            float effCrisp = baseStr * edgeGate;

            [branch] if (effCrisp > 0.002)
            {
                float dDiagA = sqrt(dDA2);
                float dDiagB = sqrt(dDB2);
                float aaHalf = clamp(fp * 0.36, 0.032, 0.32);

                // 1. Dominant perceptual color-gradient axis (handles luminance + isoluminant color edges)
                float3 gX3 = 0.5 * ((c10 + c11) - (c00 + c01));
                float3 gY3 = 0.5 * ((c01 + c11) - (c00 + c10));
                float3 sumG = (dot(gX3, gY3) >= 0.0) ? (gX3 + gY3) : (gX3 - gY3);
                float sumGLenSq = dot(sumG, sumG);
                float3 fallbackAxis = (dDiagA >= dDiagB) ? vDA : vDB;
                float3 domRaw = (sumGLenSq > 1e-6) ? sumG : fallbackAxis;
                float3 domDir = domRaw * rsqrt(max(dot(domRaw, domRaw), 1e-8));
                if (TexZeroCrispLuma(domDir) < -1e-4) domDir = -domDir;

                float s00 = dot(c00, domDir);
                float s10 = dot(c10, domDir);
                float s01 = dot(c01, domDir);
                float s11 = dot(c11, domDir);
                float sMin = min(min(s00, s10), min(s01, s11));
                float sMax = max(max(s00, s10), max(s01, s11));
                float sHalf = max(0.5 * (sMax - sMin), 1e-4);
                float sMid = 0.5 * (sMin + sMax);

                // 2. Thin dark lineart contrast guard (keeps eyelashes, bangs, plaid dark lines unbroken)
                float l00 = TexZeroCrispLuma(c00);
                float l10 = TexZeroCrispLuma(c10);
                float l01 = TexZeroCrispLuma(c01);
                float l11 = TexZeroCrispLuma(c11);
                float lMin = min(min(l00, l10), min(l01, l11));
                float lMax = max(max(l00, l10), max(l01, l11));
                float lSpan = lMax - lMin;
                float lAvg = 0.25 * (l00 + l10 + l01 + l11);
                float darkAsym = saturate(((lAvg - lMin) / max(lSpan, 1e-4) - 0.52) * 3.5);
                float lineartConf = darkAsym * smoothstep(thr, thr * 2.2 + 0.05, lSpan);
                float sThresh = sMid + sHalf * (0.16 * lineartConf);

                // 3. Continuous arbitrary-angle subpixel contour snap (eliminates oblique stair-stepping)
                float sVal = lerp(lerp(s00, s10, tx), lerp(s01, s11, tx), ty);
                float gx = 0.5 * ((s10 + s11) - (s00 + s01));
                float gy = 0.5 * ((s01 + s11) - (s00 + s10));
                float gradLen = sqrt(gx * gx + gy * gy);
                float distTexels = (sVal - sThresh) / max(gradLen, 0.25 * sHalf);
                float tEdge = smoothstep(-aaHalf, aaHalf, distTexels);

                float4 bW = float4((1.0 - tx) * (1.0 - ty), tx * (1.0 - ty), (1.0 - tx) * ty, tx * ty);
                float invPart = 1.0 / max(sHalf * 0.40, 1e-4);
                float4 sideH = saturate((float4(s00, s10, s01, s11) - sMid) * invPart * 0.5 + 0.5);
                float4 wH = bW * sideH + 1e-4 * sideH;
                float4 wL = bW * (1.0 - sideH) + 1e-4 * (1.0 - sideH);
                float3 colHigh = (c00 * wH.x + c10 * wH.y + c01 * wH.z + c11 * wH.w) / max(wH.x + wH.y + wH.z + wH.w, 1e-4);
                float3 colLow  = (c00 * wL.x + c10 * wL.y + c01 * wL.z + c11 * wL.w) / max(wL.x + wL.y + wL.z + wL.w, 1e-4);
                float3 cContour = lerp(colLow, colHigh, tEdge);

                // 4. Dual-Diagonal Correlation Bridge (exact Euclidean 45-deg AA + thin dark diagonal saddle preservation)
                float saddleConf = saturate((maxDiff - max(dDiagA, dDiagB) * 1.4 - thr) / max(maxDiff, 1e-4));
                float lDiagA = 0.5 * (l00 + l11);
                float lDiagB = 0.5 * (l01 + l10);
                bool connectB = (saddleConf > 0.25) ? (lDiagB <= lDiagA) : (dDiagB < dDiagA);

                const float diagHalf = 0.35355339;
                float diagLineBias = 0.06 * lineartConf;
                float3 cDiag = cContour;
                if (connectB)
                {
                    float s = (tx + ty - 1.0) * 0.70710678;
                    float3 cBridge = lerp(c01, c10, saturate(0.5 + 0.5 * (tx - ty)));
                    float3 cOuter = (s >= 0.0) ? c11 : c00;
                    float bridgeDark = step(TexZeroCrispLuma(cBridge), TexZeroCrispLuma(cOuter) - 0.05);
                    float splitD = diagHalf + diagLineBias * bridgeDark;
                    float w = smoothstep(splitD - aaHalf, splitD + aaHalf, abs(s));
                    cDiag = lerp(cBridge, cOuter, w);
                }
                else
                {
                    float s = (tx - ty) * 0.70710678;
                    float3 cBridge = lerp(c00, c11, saturate(0.5 * (tx + ty)));
                    float3 cOuter = (s >= 0.0) ? c10 : c01;
                    float bridgeDark = step(TexZeroCrispLuma(cBridge), TexZeroCrispLuma(cOuter) - 0.05);
                    float splitD = diagHalf + diagLineBias * bridgeDark;
                    float w = smoothstep(splitD - aaHalf, splitD + aaHalf, abs(s));
                    cDiag = lerp(cBridge, cOuter, w);
                }

                float diagDom = max(
                    saturate((abs(dDiagA - dDiagB) - 0.10 * maxDiff) / max(0.32 * maxDiff, 1e-4)),
                    saddleConf);
                float saddleW = diagDom * saturate(1.0 - gradLen / max(maxDiff * 0.65, 1e-4));
                float diagMix = saturate(max(saddleW, diagDom * 0.32));
                float3 cCrisp = lerp(cContour, cDiag, diagMix);
                outCol = lerp(colRgb, cCrisp, effCrisp);
            }
        }
    }
    return outCol;
}

//--------------------------------------------------------------------------------------------------
// Shared 0-Fetch Quad RCAS & 0-Fetch Quad MicroNormal Gradient (operates on existing 2x2 quad!)
//--------------------------------------------------------------------------------------------------
float3 TexZeroApplyQuadRcas(
    float3 colRgb,
    float3 c00, float3 c10, float3 c01, float3 c11,
    float fp, float strength)
{
    float effSr = saturate(strength) * saturate((1.20 - fp) * 3.5);
    if (effSr <= 0.005) return colRgb;

    float l00 = TexZeroCrispLuma(c00), l10 = TexZeroCrispLuma(c10), l01 = TexZeroCrispLuma(c01), l11 = TexZeroCrispLuma(c11);
    float cRng = max(max(l00, l10), max(l01, l11)) - min(min(l00, l10), min(l01, l11));
    float coring = smoothstep(0.022, 0.075, cRng);
    if (coring <= 0.001) return colRgb;

    float3 rgbMin = min(min(c00, c10), min(c01, c11));
    float3 rgbMax = max(max(c00, c10), max(c01, c11));
    float3 cMean = 0.25 * (c00 + c10 + c01 + c11);
    float boost = effSr * coring * 0.55;
    return clamp(colRgb + (colRgb - cMean) * boost, rgbMin, rgbMax);
}

float2 TexZeroComputeQuadMicroGrad(
    float3 c00, float3 c10, float3 c01, float3 c11,
    float fp, float strength)
{
    float effMn = saturate(strength) * saturate((1.20 - fp) * 3.5);
    if (effMn <= 0.005) return float2(0.0, 0.0);

    float l00 = TexZeroCrispLuma(c00), l10 = TexZeroCrispLuma(c10), l01 = TexZeroCrispLuma(c01), l11 = TexZeroCrispLuma(c11);
    float cRng = max(max(l00, l10), max(l01, l11)) - min(min(l00, l10), min(l01, l11));
    if (cRng < 0.015) return float2(0.0, 0.0);

    float dYdu = 0.5 * ((l10 + l11) - (l00 + l01));
    float dYdv = 0.5 * ((l01 + l11) - (l00 + l10));
    float2 g = float2(dYdu, dYdv) * 1.85;
    float mag = length(g);
    float coringMn = smoothstep(0.015, 0.075, mag);
    float2 gSat = g / (1.0 + abs(g) * 4.2);
    return gSat * (coringMn * effMn * 1.45);
}

// Phase 21: Ultra-lean Runtime Procedural Micro-Detail (precomputed uvGrad, pre-normalized axis, 2-harmonic hair!)
void TexZeroApplyProceduralDetailRuntimeGrad(
    float2 ruv, float fw,
    uint detailMode, float detailStrength, float4 detailParams,
    inout float3 colRgb, inout float2 outMicroGrad)
{
    if (detailMode < 2u || detailStrength <= 0.002) return;
    float baseStr = saturate(detailStrength) * saturate(detailParams.w);
    float freq = max(detailParams.z, 16.0);
    float mipFade = saturate((0.36 - fw * freq) * 4.5);
    float effStr = baseStr * mipFade;
    [branch] if (effStr > 0.002)
    {
        // detailParams.xy is unit-normalized by ProceduralMicroDetailAnalyzer (avoids per-pixel sqrt/div!)
        float2 axis = detailParams.xy;
        float2 perp = float2(-axis.y, axis.x);
        const float invTwoPi = 0.15915494;

        [branch] if (detailMode == 2u)
        {
            // Compact 2-harmonic anisotropic hair strand sheen + micro-groove (saves 2 wave ops on multi-layer hair!)
            float sAlong = dot(ruv, axis);
            float sAcross = dot(ruv, perp);
            float wobble = 0.14 * TexZeroFastSin01(sAlong * (18.0 * invTwoPi));
            float s1, c1, s2, c2;
            TexZeroFastSinCos01(sAcross * freq + wobble, s1, c1);
            TexZeroFastSinCos01(sAcross * freq * 1.73 + sAlong * 7.0, s2, c2);
            float h = 0.65 * s1 + 0.35 * s2;
            float dh = 0.65 * c1 + 0.35 * 1.73 * c2;
            colRgb = saturate(colRgb * (1.0 + h * effStr * 0.042));
            outMicroGrad += perp * (clamp(dh, -2.5, 2.5) * effStr * 0.11);
        }
        else [branch] if (detailMode == 3u)
        {
            float u01 = dot(ruv, axis) * freq;
            float v01 = dot(ruv, perp) * freq;
            float su, cu, sv, cv, suh, cuh, svh, cvh;
            TexZeroFastSinCos01(u01, su, cu);
            TexZeroFastSinCos01(v01, sv, cv);
            TexZeroFastSinCos01(u01 * 0.5, suh, cuh);
            TexZeroFastSinCos01(v01 * 0.5, svh, cvh);
            float weave = 0.5 * (su * cvh + sv * cuh);
            float dU = 0.5 * (cu * cvh - 0.5 * sv * suh);
            float dV = 0.5 * (cv * cuh - 0.5 * su * svh);
            float2 gUv = axis * dU + perp * dV;
            colRgb = saturate(colRgb * (1.0 + weave * effStr * 0.036));
            outMicroGrad += gUv * (effStr * 0.12);
        }
        else
        {
            float2 q01 = ruv * freq;
            float pX = q01.x + (0.6 * invTwoPi) * TexZeroFastSin01(q01.y * 1.37);
            float pY = q01.y * 1.13 - (0.6 * invTwoPi) * TexZeroFastSin01(q01.x * 1.49);
            float g1, cg1, g2, cg2;
            TexZeroFastSinCos01(pX, g1, cg1);
            TexZeroFastSinCos01(pY, g2, cg2);
            float h = 0.5 * (g1 + g2);
            colRgb = saturate(colRgb * (1.0 + h * effStr * 0.028));
            outMicroGrad += float2(cg1, cg2) * (effStr * 0.08);
        }
    }
}

void TexZeroApplyProceduralDetailRuntime(
    float2 ruv, float2 duvdx, float2 duvdy,
    uint detailMode, float detailStrength, float4 detailParams,
    inout float3 colRgb, inout float2 outMicroGrad)
{
    TexZeroApplyProceduralDetailRuntimeGrad(ruv, max(length(duvdx), length(duvdy)), detailMode, detailStrength, detailParams, colRgb, outMicroGrad);
}

#endif
