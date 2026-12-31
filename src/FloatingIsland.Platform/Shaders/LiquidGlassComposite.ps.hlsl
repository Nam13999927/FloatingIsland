Texture2D SharpBackdrop : register(t0);
Texture2D BlurBackdrop  : register(t1);
Texture2D GrainTex      : register(t2);
SamplerState LinearClamp : register(s0);
SamplerState LinearWrap  : register(s1);

cbuffer GlassParams : register(b0)
{
    float2 CanvasSizePx;        // offset 0
    float  DpiScale;            // offset 8
    float  StyleMode;           // offset 12 (0 = Crystal, 1 = Smoky)

    float4 MainRectPx;          // offset 16 (x, y, w, h)

    float  MainCornerPx;        // offset 32
    float  MainEarPx;           // offset 36
    float  MainShape;           // offset 40 (0 = Notch, 1 = Pill)
    float  MainOpacity;         // offset 44

    float4 SatRectPx;           // offset 48 (x, y, w, h)

    float  SatCornerPx;         // offset 64
    float  SatOpacity;          // offset 68
    float  MorphKPx;            // offset 72
    float  Refraction;          // offset 76

    float  BlurAmount;          // offset 80
    float  AdaptiveScrim;       // offset 84
    float  ReducedMotion;       // offset 88
    float  TimeSec;             // offset 92

    float2 CursorPosPx;         // offset 96
    float  HoverIntensity;      // offset 104
    float  ShadowOpacity;       // offset 108

    float4 CacheRegionCanvasPx; // offset 112 (originX, originY, width, height in canvas px)

    float2 SharpUvOffset;       // offset 128 (maps CacheRegionCanvasPx [0..1] into SharpBackdrop)
    float2 SharpUvScale;        // offset 136

    float2 BlurUvScale;         // offset 144 (active blur size / allocated blur texture size)
    float2 SharpTexelSize;      // offset 152 (1 / SharpBackdrop dimensions)
};

struct PSInput
{
    float4 Position : SV_Position;
    float2 UV       : TEXCOORD0;
};

float QuinticSmooth(float t)
{
    t = saturate(t);
    return t * t * t * (t * (t * 6.0 - 15.0) + 10.0);
}

// Smooth C1-continuous rounded rectangle SDF (returns unit normal + corner taper to prevent inner pinhole discontinuity)
float SdRoundedRectC1(float2 p, float2 halfSize, float r, out float2 unitGradOut, out float cornerFadeOut)
{
    float rad = clamp(r, 0.5, min(halfSize.x, halfSize.y));
    float2 inner = max(halfSize - rad, float2(0.0, 0.0));
    float2 q = abs(p) - inner;

    float d;
    float2 nAbs;
    if (q.x > 0.0 && q.y > 0.0)
    {
        float len = max(length(q), 1e-5);
        d = len - rad;
        nAbs = q / len;
    }
    else if (q.x > 0.0)
    {
        d = q.x - rad;
        nAbs = float2(1.0, 0.0);
    }
    else if (q.y > 0.0)
    {
        d = q.y - rad;
        nAbs = float2(0.0, 1.0);
    }
    else
    {
        // Smooth cubic blend between horizontal and vertical interior distance planes
        float sum = min(q.x + q.y, -1e-5);
        float t = saturate(q.y / sum);
        float s = t * t * (3.0 - 2.0 * t);
        float invLen = rsqrt(max(s * s + (1.0 - s) * (1.0 - s), 1e-5));
        d = s * q.x + (1.0 - s) * q.y - rad;
        nAbs = float2(s, 1.0 - s) * invLen;
    }

    float k = max(rad * 0.5, 1.0);
    float ft = saturate(length(q) / k);
    cornerFadeOut = ft * ft * (3.0 - 2.0 * ft);
    unitGradOut = float2(p.x < 0.0 ? -nAbs.x : nAbs.x, p.y < 0.0 ? -nAbs.y : nAbs.y);
    return d;
}

float SdRoundedBoxSimple(float2 p, float2 halfSize, float r)
{
    float rad = clamp(r, 0.5, min(halfSize.x, halfSize.y));
    float2 q = abs(p) - halfSize + rad;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - rad;
}

float SdNotchWithEars(float2 px, float4 rect, float cornerR, float earR)
{
    float w = max(rect.z, 4.0);
    float h = max(rect.w, 2.0);
    float2 local = px - rect.xy;

    float ear = clamp(earR, 0.0, min(w * 0.15, h * 0.48));
    float bodyW = max(4.0, w - ear * 2.0);
    float maxBottomR = max(1.0, min(bodyW * 0.48, h - ear));
    float r = clamp(cornerR, 1.0, maxBottomR);

    float bodyTop = -max(r, ear) - 4.0;
    float2 bodyCenter = float2(w * 0.5, (bodyTop + h) * 0.5);
    float2 bodyHalf = float2(bodyW * 0.5, (h - bodyTop) * 0.5);
    float dBody = SdRoundedBoxSimple(local - bodyCenter, bodyHalf, r);

    float d = max(dBody, -local.y);

    if (ear > 0.5)
    {
        float2 leftCenter = float2(0.0, ear);
        float2 rightCenter = float2(w, ear);
        float dLeftCut = ear - length(local - leftCenter);
        float dRightCut = ear - length(local - rightCenter);
        float dEarLeft = max(max(-local.y, local.y - ear), max(-local.x, local.x - ear));
        dEarLeft = max(dEarLeft, dLeftCut);
        float dEarRight = max(max(-local.y, local.y - ear), max(local.x - w, (w - ear) - local.x));
        dEarRight = max(dEarRight, dRightCut);
        d = min(d, min(dEarLeft, dEarRight));
    }

    return d;
}

float SmoothMin(float a, float b, float k)
{
    if (k <= 0.01)
        return min(a, b);
    float h = clamp(0.5 + 0.5 * (b - a) / k, 0.0, 1.0);
    return lerp(b, a, h) - k * h * (1.0 - h);
}

float EvalMainSdfAndGrad(float2 px, out float2 gradOut, out float cornerFadeOut)
{
    gradOut = float2(0.0, 0.0);
    cornerFadeOut = 1.0;
    if (MainOpacity <= 0.005 || MainRectPx.z < 2.0 || MainRectPx.w < 2.0)
        return 1e5;

    if (MainShape > 0.5)
    {
        float2 halfSize = MainRectPx.zw * 0.5;
        float2 center = MainRectPx.xy + halfSize;
        return SdRoundedRectC1(px - center, halfSize, MainCornerPx, gradOut, cornerFadeOut);
    }

    return SdNotchWithEars(px, MainRectPx, MainCornerPx, MainEarPx);
}

float EvalSatSdfAndGrad(float2 px, out float2 gradOut, out float cornerFadeOut)
{
    gradOut = float2(0.0, 0.0);
    cornerFadeOut = 1.0;
    if (SatOpacity <= 0.005 || SatRectPx.z < 2.0 || SatRectPx.w < 2.0)
        return 1e5;

    float2 halfSize = SatRectPx.zw * 0.5;
    float2 center = SatRectPx.xy + halfSize;
    return SdRoundedRectC1(px - center, halfSize, SatCornerPx, gradOut, cornerFadeOut);
}

float ComputeMorphKLocal(float2 px)
{
    if (MorphKPx <= 0.01 || SatOpacity <= 0.01 || MainOpacity <= 0.01)
        return 0.0;

    float envTop = min(MainRectPx.y, SatRectPx.y);
    float envBottom = max(MainRectPx.y + MainRectPx.w, SatRectPx.y + SatRectPx.w);
    float envH = max(envBottom - envTop, 4.0);
    float margin = clamp(min(envH * 0.36, MorphKPx * 0.9), 1.0, envH * 0.48);
    float wy = smoothstep(envTop, envTop + margin, px.y)
             * (1.0 - smoothstep(envBottom - margin, envBottom, px.y));
    return MorphKPx * wy;
}

float CombineMorphSdf(float2 px, float dMain, float dSat)
{
    float kLocal = ComputeMorphKLocal(px);
    if (kLocal <= 0.01)
        return min(dMain, dSat);
    return SmoothMin(dMain, dSat, kLocal);
}

float EvalCombinedSdf(float2 px)
{
    float2 unused;
    float unusedFade;
    float dMain = EvalMainSdfAndGrad(px, unused, unusedFade);
    float dSat = EvalSatSdfAndGrad(px, unused, unusedFade);
    return CombineMorphSdf(px, dMain, dSat);
}

float2 CanvasPxToSharpUv(float2 canvasPx)
{
    float2 cacheSize = max(CacheRegionCanvasPx.zw, float2(1.0, 1.0));
    float2 norm = (canvasPx - CacheRegionCanvasPx.xy) / cacheSize;
    float2 minUv = SharpUvOffset + SharpTexelSize * 0.5;
    float2 maxUv = max(minUv, SharpUvOffset + SharpUvScale - SharpTexelSize * 0.5);
    return clamp(SharpUvOffset + norm * SharpUvScale, minUv, maxUv);
}

float2 CanvasPxToBlurUv(float2 canvasPx)
{
    float2 cacheSize = max(CacheRegionCanvasPx.zw, float2(1.0, 1.0));
    float2 blurActive = max(floor(cacheSize * 0.5), float2(1.0, 1.0));
    float2 norm = (canvasPx - CacheRegionCanvasPx.xy) / cacheSize;
    float2 minUv = 0.5 * BlurUvScale / blurActive;
    float2 maxUv = max(minUv, BlurUvScale - minUv);
    return clamp(norm * BlurUvScale, minUv, maxUv);
}

// 5-tap continuous anisotropic dispersion filter (3 radial + 2 tangential taps)
float SampleCaSharp(float2 basePx, float2 n, float dispPx, float signedCaPx, float3 chMask)
{
    float result = 0.0;
    if (abs(signedCaPx) <= 0.05)
    {
        result = dot(SharpBackdrop.Sample(LinearClamp, CanvasPxToSharpUv(basePx + n * dispPx)).rgb, chMask);
    }
    else
    {
        float absCa = abs(signedCaPx);
        float trans = 0.75 * max(DpiScale, 1.0);
        float fp = QuinticSmooth((absCa - 0.05) / trans);
        float softCa = (signedCaPx >= 0.0 ? 1.0 : -1.0) * (absCa - 0.05);

        float d0 = dispPx + softCa * (1.0 - 0.35 * fp);
        float d1 = dispPx + softCa;
        float d2 = dispPx + softCa * (1.0 + 0.35 * fp);
        float spread = max(absCa * 0.45, 0.75 * DpiScale) * fp;
        float2 tangent = float2(-n.y, n.x) * spread;

        result = 0.20 * dot(SharpBackdrop.Sample(LinearClamp, CanvasPxToSharpUv(basePx + n * d0)).rgb, chMask);
        result += 0.30 * dot(SharpBackdrop.Sample(LinearClamp, CanvasPxToSharpUv(basePx + n * d1)).rgb, chMask);
        result += 0.15 * dot(SharpBackdrop.Sample(LinearClamp, CanvasPxToSharpUv(basePx + n * d1 + tangent)).rgb, chMask);
        result += 0.15 * dot(SharpBackdrop.Sample(LinearClamp, CanvasPxToSharpUv(basePx + n * d1 - tangent)).rgb, chMask);
        result += 0.20 * dot(SharpBackdrop.Sample(LinearClamp, CanvasPxToSharpUv(basePx + n * d2)).rgb, chMask);
    }
    return result;
}

float SampleCaBlur(float2 basePx, float2 n, float dispPx, float signedCaPx, float3 chMask)
{
    float result = 0.0;
    if (abs(signedCaPx) <= 0.05)
    {
        result = dot(BlurBackdrop.Sample(LinearClamp, CanvasPxToBlurUv(basePx + n * dispPx)).rgb, chMask);
    }
    else
    {
        float absCa = abs(signedCaPx);
        float trans = 0.75 * max(DpiScale, 1.0);
        float fp = QuinticSmooth((absCa - 0.05) / trans);
        float softCa = (signedCaPx >= 0.0 ? 1.0 : -1.0) * (absCa - 0.05);

        float d0 = dispPx + softCa * (1.0 - 0.35 * fp);
        float d1 = dispPx + softCa;
        float d2 = dispPx + softCa * (1.0 + 0.35 * fp);
        float spread = max(absCa * 0.45, 0.75 * DpiScale) * fp;
        float2 tangent = float2(-n.y, n.x) * spread;

        result = 0.20 * dot(BlurBackdrop.Sample(LinearClamp, CanvasPxToBlurUv(basePx + n * d0)).rgb, chMask);
        result += 0.30 * dot(BlurBackdrop.Sample(LinearClamp, CanvasPxToBlurUv(basePx + n * d1)).rgb, chMask);
        result += 0.15 * dot(BlurBackdrop.Sample(LinearClamp, CanvasPxToBlurUv(basePx + n * d1 + tangent)).rgb, chMask);
        result += 0.15 * dot(BlurBackdrop.Sample(LinearClamp, CanvasPxToBlurUv(basePx + n * d1 - tangent)).rgb, chMask);
        result += 0.20 * dot(BlurBackdrop.Sample(LinearClamp, CanvasPxToBlurUv(basePx + n * d2)).rgb, chMask);
    }
    return result;
}

// Rational approximation of tanh(x) for smooth macOS-style cluster shadow falloff
float FastTanh(float x)
{
    float tx = clamp(x, -4.8, 4.8);
    float tx2 = tx * tx;
    return clamp(
        tx * (135135.0 + tx2 * (17325.0 + tx2 * (378.0 + tx2)))
           / (135135.0 + tx2 * (62370.0 + tx2 * (3150.0 + tx2 * 28.0))),
        -1.0,
        1.0);
}

float4 main(PSInput input) : SV_Target
{
    float2 px = input.UV * CanvasSizePx;

    float2 gMain, gSat;
    float fMain, fSat;
    float dMain = EvalMainSdfAndGrad(px, gMain, fMain);
    float dSat = EvalSatSdfAndGrad(px, gSat, fSat);
    bool isMorphing = (MorphKPx > 0.01 && SatOpacity > 0.01 && MainOpacity > 0.01);
    float d = isMorphing ? CombineMorphSdf(px, dMain, dSat) : min(dMain, dSat);

    // Quick reject well outside soft shadow halo
    float shadowSpread = 36.0 * DpiScale;
    if (d > shadowSpread * 1.45)
        return float4(0.0, 0.0, 0.0, 0.0);

    // Soft tanh drop shadow
    float2 shadowOffsetPx = float2(4.0 * DpiScale, 7.0 * DpiScale);
    float dShadow = EvalCombinedSdf(px - shadowOffsetPx);
    float th = FastTanh(dShadow / (16.0 * DpiScale));
    float shadowAlpha = saturate(0.5 * (1.0 - th) * 0.36 * saturate(ShadowOpacity) * saturate(max(MainOpacity, SatOpacity)));

    // Crisp anti-aliased edge coverage
    float aa = max(1.0, DpiScale * 0.75);
    float coverage = 1.0 - smoothstep(-aa * 0.5, aa * 0.5, d);

    if (coverage <= 0.001)
        return float4(0.0, 0.0, 0.0, shadowAlpha);

    // Smooth blend weight between Main (0) and Satellite (1) across the droplet morph bridge
    float kLocal = isMorphing ? ComputeMorphKLocal(px) : 0.0;
    float shapeBlendT = (kLocal > 0.01)
        ? smoothstep(-kLocal, kLocal, dMain - dSat)
        : ((dSat < dMain) ? 1.0 : 0.0);

    // Smooth outward unit normal (analytical C1 when standalone Pill/Sat, finite difference for Notch/morph)
    float2 n;
    float cornerFade;
    if (!isMorphing && (MainShape > 0.5 || dSat < dMain))
    {
        n = (dSat < dMain) ? gSat : gMain;
        cornerFade = (dSat < dMain) ? fSat : fMain;
    }
    else
    {
        float eps = max(0.6, DpiScale * 0.55);
        float dx = EvalCombinedSdf(px + float2(eps, 0.0)) - EvalCombinedSdf(px - float2(eps, 0.0));
        float dy = EvalCombinedSdf(px + float2(0.0, eps)) - EvalCombinedSdf(px - float2(0.0, eps));
        float2 grad = float2(dx, dy);
        float gLen = length(grad);
        n = (gLen > 1e-4) ? (grad / gLen) : float2(0.0, 0.0);
        cornerFade = lerp(fMain, fSat, shapeBlendT);
    }

    // Smoothly blend active shape min dimension across morph bridge so rimWidth never jumps at dSat == dMain
    float mainMinDim = min(MainRectPx.z, MainRectPx.w);
    float satMinDim = min(SatRectPx.z, SatRectPx.w);
    float minShapeDim = lerp(mainMinDim, satMinDim, shapeBlendT);
    float rimWidth = clamp(38.0 * DpiScale, 12.0, max(12.0, minShapeDim * 0.42));

    // Base blur/sharp interior mix (so Blur=0% looks crisp like clear glass)
    float bt = saturate(BlurAmount);
    float blurMixInterior = lerp(0.06, 1.0, smoothstep(0.0, 0.35, bt));

    // Broad convex meniscus refraction + 5-tap continuous anisotropic CA + outer rim clarity blend
    float refr = saturate(Refraction);
    float3 glassRgb;
    if (d > -rimWidth && refr > 0.005)
    {
        float u = saturate(-d / rimWidth);
        float k = saturate(1.0 - u);
        float edgeAlign = k * k * (2.0 - k); // bounded max slope 4/3

        float bendPx = lerp(0.0, 14.0 * DpiScale, refr);
        float caPx = lerp(0.0, 4.6 * DpiScale, refr);
        float strain = (4.0 / 3.0) * (bendPx + 1.65 * caPx);
        float lensStrength = min(1.0, 0.65 * rimWidth / max(strain, 1e-4));

        // Attenuate displacement by cornerFade so inner corner centers taper smoothly to zero without snapping
        float dispPx = -bendPx * edgeAlign * lensStrength * cornerFade;
        float caSignedPx = 0.88 * edgeAlign * caPx * lensStrength * cornerFade;

        float2 refrBlurUv = CanvasPxToBlurUv(px + n * dispPx);
        float3 blurRefr = float3(
            SampleCaBlur(px, n, dispPx, -caSignedPx, float3(1.0, 0.0, 0.0)),
            BlurBackdrop.Sample(LinearClamp, refrBlurUv).g,
            SampleCaBlur(px, n, dispPx, caSignedPx, float3(0.0, 0.0, 1.0)));

        // Outer rim clarity blend revealing crisp refracted glass edge over frosted interior
        float blurT = bt * (2.0 - bt);
        float clarityReach = 0.88 - 0.48 * blurT;
        float clarity = 0.0;
        if (u < clarityReach)
        {
            float s = saturate(1.0 - u / clarityReach);
            float f = QuinticSmooth(s);
            float fEff = f * (1.0 + blurT * (f * f - 1.0));
            clarity = 0.56 * (1.0 - 0.70 * blurT) * fEff;
        }

        if (clarity > 0.002 || blurMixInterior < 0.999)
        {
            float caSharp = caSignedPx * 0.55;
            float2 refrSharpUv = CanvasPxToSharpUv(px + n * dispPx);
            float3 sharpRefr = float3(
                SampleCaSharp(px, n, dispPx, -caSharp, float3(1.0, 0.0, 0.0)),
                SharpBackdrop.Sample(LinearClamp, refrSharpUv).g,
                SampleCaSharp(px, n, dispPx, caSharp, float3(0.0, 0.0, 1.0)));
            float3 baseRefr = lerp(sharpRefr, blurRefr, blurMixInterior);
            glassRgb = lerp(baseRefr, sharpRefr, clarity);
        }
        else
        {
            glassRgb = blurRefr;
        }
    }
    else
    {
        float2 baseSharpUv = CanvasPxToSharpUv(px);
        float2 baseBlurUv = CanvasPxToBlurUv(px);
        float3 baseSharp = SharpBackdrop.Sample(LinearClamp, baseSharpUv).rgb;
        float3 baseBlur = BlurBackdrop.Sample(LinearClamp, baseBlurUv).rgb;
        glassRgb = lerp(baseSharp, baseBlur, blurMixInterior);
    }

    // Subtle Crystal/Smoky tint + curved adaptive WCAG AA dark scrim
    float3 tintColor = (StyleMode > 0.5)
        ? float3(0.055, 0.062, 0.088)
        : float3(0.92, 0.95, 1.0);
    float tintStrength = (StyleMode > 0.5) ? 0.14 : 0.04;
    glassRgb = lerp(glassRgb, tintColor, tintStrength);
    glassRgb *= (1.0 - saturate(AdaptiveScrim));

    // Subtle tileable 128x128 film grain to prevent 8-bit banding
    float grain = GrainTex.Sample(LinearWrap, px / 128.0).r;
    glassRgb = saturate(glassRgb + (grain - 0.5) * 0.022);

    // Directional Apple/Lumen bevel + cubic meniscus specular highlight
    float band = 2.5 * DpiScale;
    float rimEdge = (d >= -band)
        ? ((0.09 + 0.28 * max(-n.x * 0.6 - n.y * 0.8, 0.0)) * saturate(1.0 + min(d, 0.0) / band))
        : 0.0;

    float liquidSpec = 0.0;
    float specW = max(rimWidth * 0.34, 4.0 * DpiScale);
    if (-d < specW && d <= 0.5)
    {
        float ledge = saturate(1.0 - max(-d, 0.0) / specW);
        float lightDir = max(-n.x * 0.55 - n.y * 0.83, 0.0) + max(n.x * 0.40 + n.y * 0.60, 0.0) * 0.35;
        liquidSpec = (ledge * ledge * ledge * (18.0 + 36.0 * lightDir)) / 255.0;
    }

    // Cursor-tracking specular sweep concentrated on bevel rim so interior text stays readable
    float cursorSpec = 0.0;
    if (ReducedMotion < 0.5 && HoverIntensity > 0.005)
    {
        float bevelT = saturate(1.0 - max(-d, 0.0) / max(18.0 * DpiScale, 6.0));
        float edgeCurve = bevelT * bevelT * (3.0 - 2.0 * bevelT);
        float2 toCursor = CursorPosPx - px;
        float dist = length(toCursor);
        float glow = exp(-dist / (95.0 * DpiScale));
        float3 normal3 = normalize(float3(n * edgeCurve * 0.9, sqrt(saturate(1.0 - edgeCurve * 0.78))));
        float3 lightDir3 = normalize(float3(toCursor / max(dist, 1.0), 0.75));
        float ndotl = saturate(dot(normal3, lightDir3));
        cursorSpec = (pow(ndotl, 6.0) * 0.36 + glow * 0.06) * saturate(HoverIntensity) * (0.10 + 0.90 * edgeCurve);
    }

    // Keep top edge of Notch subtle at monitor frame boundary
    if (MainShape < 0.5 && (px.y - MainRectPx.y) < 1.5 * DpiScale)
    {
        rimEdge *= 0.25;
        liquidSpec *= 0.25;
    }

    // Screen-blend rim catchlight so highlights stay glassy without clipping darks gray
    glassRgb = saturate(glassRgb + (1.0 - glassRgb) * rimEdge + (liquidSpec + cursorSpec) * float3(0.96, 0.98, 1.0));

    // Smooth SDF-proximity opacity blend for droplet morphing
    float shapeOpacity = lerp(saturate(MainOpacity), saturate(SatOpacity), shapeBlendT);

    float glassAlpha = coverage * shapeOpacity;
    float outAlpha = glassAlpha + shadowAlpha * (1.0 - glassAlpha);
    float3 outRgb = glassRgb * glassAlpha; // shadow rgb is (0,0,0)
    return float4(outRgb, outAlpha);
}
