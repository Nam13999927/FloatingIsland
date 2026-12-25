Texture2D SharpBackdrop : register(t0);
Texture2D BlurBackdrop  : register(t1);
SamplerState LinearClamp : register(s0);

cbuffer GlassParams : register(b0)
{
    float2 CanvasSizePx;     // offset 0
    float  DpiScale;         // offset 8
    float  StyleMode;        // offset 12 (0 = Crystal, 1 = Smoky)

    float4 MainRectPx;       // offset 16 (x, y, w, h)

    float  MainCornerPx;     // offset 32
    float  MainEarPx;        // offset 36
    float  MainShape;        // offset 40 (0 = Notch, 1 = Pill)
    float  MainOpacity;      // offset 44

    float4 SatRectPx;        // offset 48 (x, y, w, h)

    float  SatCornerPx;      // offset 64
    float  SatOpacity;       // offset 68
    float  MorphKPx;         // offset 72
    float  Refraction;       // offset 76

    float  BlurAmount;       // offset 80
    float  AdaptiveScrim;    // offset 84
    float  ReducedMotion;    // offset 88
    float  TimeSec;          // offset 92

    float2 CursorPosPx;      // offset 96
    float  HoverIntensity;   // offset 104
    float  ShadowOpacity;    // offset 108

    float4 RoiOriginSizePx;  // offset 112 (roiX, roiY, roiW, roiH in canvas-relative px)

    float2 SharpUvScale;     // offset 128 (roiW / sharpAllocW, roiH / sharpAllocH)
    float2 BlurUvScale;      // offset 136 (halfW / blurAllocW, halfH / blurAllocH)
};

struct PSInput
{
    float4 Position : SV_Position;
    float2 UV       : TEXCOORD0;
};

float SdRoundedBox(float2 p, float2 halfSize, float r)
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

    // Body extends upward above y=0 so top edge stays flat instead of rounded
    float bodyTop = -max(r, ear) - 4.0;
    float2 bodyCenter = float2(w * 0.5, (bodyTop + h) * 0.5);
    float2 bodyHalf = float2(bodyW * 0.5, (h - bodyTop) * 0.5);
    float dBody = SdRoundedBox(local - bodyCenter, bodyHalf, r);

    // Cut cleanly at y = 0 (top edge of the monitor)
    float d = max(dBody, -local.y);

    // Concave top ears matching NotchChrome.CreateClipGeometry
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

float EvalMainSdf(float2 px)
{
    if (MainOpacity <= 0.005 || MainRectPx.z < 2.0 || MainRectPx.w < 2.0)
        return 1e5;

    if (MainShape > 0.5)
    {
        float2 halfSize = MainRectPx.zw * 0.5;
        float2 center = MainRectPx.xy + halfSize;
        return SdRoundedBox(px - center, halfSize, MainCornerPx);
    }

    return SdNotchWithEars(px, MainRectPx, MainCornerPx, MainEarPx);
}

float EvalSatSdf(float2 px)
{
    if (SatOpacity <= 0.005 || SatRectPx.z < 2.0 || SatRectPx.w < 2.0)
        return 1e5;

    float2 halfSize = SatRectPx.zw * 0.5;
    float2 center = SatRectPx.xy + halfSize;
    return SdRoundedBox(px - center, halfSize, SatCornerPx);
}

float EvalCombinedSdf(float2 px)
{
    float dMain = EvalMainSdf(px);
    float dSat = EvalSatSdf(px);
    if (MorphKPx > 0.01 && SatOpacity > 0.01 && MainOpacity > 0.01)
        return SmoothMin(dMain, dSat, MorphKPx);
    return min(dMain, dSat);
}

float2 CanvasPxToSharpUv(float2 canvasPx)
{
    float2 roiSize = max(RoiOriginSizePx.zw, float2(1.0, 1.0));
    float2 norm = (canvasPx - RoiOriginSizePx.xy) / roiSize;
    float2 minUv = 0.5 * SharpUvScale / roiSize;
    float2 maxUv = max(minUv, SharpUvScale - minUv);
    return clamp(norm * SharpUvScale, minUv, maxUv);
}

float2 CanvasPxToBlurUv(float2 canvasPx)
{
    float2 roiSize = max(RoiOriginSizePx.zw, float2(1.0, 1.0));
    float2 blurActive = max(floor(roiSize * 0.5), float2(1.0, 1.0));
    float2 norm = (canvasPx - RoiOriginSizePx.xy) / roiSize;
    float2 minUv = 0.5 * BlurUvScale / blurActive;
    float2 maxUv = max(minUv, BlurUvScale - minUv);
    return clamp(norm * BlurUvScale, minUv, maxUv);
}

float4 main(PSInput input) : SV_Target
{
    float2 px = input.UV * CanvasSizePx;
    float d = EvalCombinedSdf(px);

    // Quick reject outside drop-shadow halo
    float shadowSpread = 22.0 * DpiScale;
    if (d > shadowSpread * 1.4)
        return float4(0.0, 0.0, 0.0, 0.0);

    // Unified soft drop shadow outside SDF
    float2 shadowOffsetPx = float2(0.0, 4.5 * DpiScale);
    float dShadow = EvalCombinedSdf(px - shadowOffsetPx);
    float shadowAlpha = exp(-max(dShadow, 0.0) / (7.5 * DpiScale)) * 0.34;
    shadowAlpha *= saturate(ShadowOpacity) * saturate(max(MainOpacity, SatOpacity));

    // AA edge coverage for the glass shell
    float aa = max(1.0, DpiScale * 0.75);
    float coverage = 1.0 - smoothstep(-aa * 0.5, aa * 0.5, d);

    // When purely outside glass shell, return premultiplied shadow
    if (coverage <= 0.001)
        return float4(0.0, 0.0, 0.0, shadowAlpha);

    // Compute pseudo-normal from SDF gradient
    float eps = max(1.0, DpiScale * 0.85);
    float dx = EvalCombinedSdf(px + float2(eps, 0.0)) - EvalCombinedSdf(px - float2(eps, 0.0));
    float dy = EvalCombinedSdf(px + float2(0.0, eps)) - EvalCombinedSdf(px - float2(0.0, eps));
    float2 grad = float2(dx, dy);
    float gradLen = max(length(grad), 1e-4);
    float2 n2 = grad / gradLen;

    // Convex bevel band where lensing/refraction and rim curvature peak
    float bevelWidth = clamp(18.0 * DpiScale, 8.0, 34.0);
    float depthInside = max(-d, 0.0);
    float bevelT = saturate(1.0 - depthInside / bevelWidth);
    float edgeCurve = bevelT * bevelT * (3.0 - 2.0 * bevelT); // steeper near rim

    // Fake 3D surface normal
    float zTilt = sqrt(saturate(1.0 - edgeCurve * 0.78));
    float3 normal = normalize(float3(n2 * edgeCurve * 0.92, zTilt));

    // Snell's Law refraction offset (IOR ~ 1.52 -> eta = 0.658)
    float3 viewDir = float3(0.0, 0.0, -1.0);
    float3 refracted = refract(viewDir, normal, 1.0 / 1.52);
    float maxDisplacePx = lerp(0.0, 22.0 * DpiScale, saturate(Refraction));
    float2 displacePx = refracted.xy * maxDisplacePx * (0.28 + 0.72 * edgeCurve);

    // Sample backdrop with subtle RGB chromatic dispersion along curved rim
    float dispersionPx = edgeCurve * saturate(Refraction) * 2.1 * DpiScale;
    float2 dispDir = n2 * dispersionPx;

    float2 sharpBase = CanvasPxToSharpUv(px + displacePx);
    float2 sharpR = CanvasPxToSharpUv(px + displacePx - dispDir * 0.85);
    float2 sharpB = CanvasPxToSharpUv(px + displacePx + dispDir * 1.15);

    float2 blurBase = CanvasPxToBlurUv(px + displacePx);
    float2 blurR = CanvasPxToBlurUv(px + displacePx - dispDir * 0.85);
    float2 blurB = CanvasPxToBlurUv(px + displacePx + dispDir * 1.15);

    float3 sharpCol = float3(
        SharpBackdrop.Sample(LinearClamp, sharpR).r,
        SharpBackdrop.Sample(LinearClamp, sharpBase).g,
        SharpBackdrop.Sample(LinearClamp, sharpB).b);

    float3 blurCol = float3(
        BlurBackdrop.Sample(LinearClamp, blurR).r,
        BlurBackdrop.Sample(LinearClamp, blurBase).g,
        BlurBackdrop.Sample(LinearClamp, blurB).b);

    // Rim stays crisper to reveal optical bending; interior blends toward Dual Kawase blur for legibility
    float interiorBlurFactor = lerp(0.18, 0.92, saturate(BlurAmount));
    float rimSharpness = edgeCurve * (0.58 * saturate(Refraction) + 0.15);
    float blurMix = saturate(interiorBlurFactor * (1.0 - rimSharpness));
    float3 glassRgb = lerp(sharpCol, blurCol, blurMix);

    // Subtle Crystal/Smoky tint + adaptive WCAG AA dark scrim
    float3 tintColor = (StyleMode > 0.5)
        ? float3(0.055, 0.062, 0.088) // Smoky cool slate
        : float3(0.88, 0.92, 1.0);    // Crystal icy tint
    float tintStrength = (StyleMode > 0.5) ? 0.14 : 0.05;
    glassRgb = lerp(glassRgb, tintColor, tintStrength);
    glassRgb *= (1.0 - saturate(AdaptiveScrim));

    // Inner depth vignette for pill thickness
    float innerRimShadow = smoothstep(0.0, 4.5 * DpiScale, depthInside);
    glassRgb *= lerp(0.92, 1.0, innerRimShadow);

    // Fresnel rim catchlight (brighter top, gentle lower bounce)
    float fresnel = pow(saturate(1.0 - normal.z), 2.35);
    float topBias = saturate(-n2.y * 0.65 + 0.45);
    float bottomBounce = saturate(n2.y * 0.60 + 0.15) * 0.35;
    float rimMask = 1.0 - smoothstep(0.0, 3.0 * DpiScale, depthInside);
    float rimHighlight = (fresnel * lerp(0.32, 0.72, topBias) + rimMask * (0.28 * topBias + 0.10 * bottomBounce));

    // Keep top edge of Notch cleaner at Y=0 so ear bevel matches monitor frame
    if (MainShape < 0.5 && (px.y - MainRectPx.y) < 1.5 * DpiScale)
        rimHighlight *= 0.25;

    // Cursor-tracking specular sweep concentrated on bevel rim so interior text keeps WCAG AA contrast
    float specular = 0.0;
    if (ReducedMotion < 0.5 && HoverIntensity > 0.005)
    {
        float2 toCursor = CursorPosPx - px;
        float dist = length(toCursor);
        float glow = exp(-dist / (95.0 * DpiScale));
        float3 lightDir = normalize(float3(toCursor / max(dist, 1.0), 0.75));
        float ndotl = saturate(dot(normal, lightDir));
        specular = (pow(ndotl, 6.0) * 0.42 + glow * 0.08) * saturate(HoverIntensity) * (0.12 + 0.88 * edgeCurve);
    }

    glassRgb += (rimHighlight * 0.62 + specular) * float3(0.96, 0.98, 1.0);

    // Subtle crisp 1px outer specular hairline
    float hairline = (1.0 - smoothstep(0.0, 1.35 * DpiScale, abs(d + 0.5 * DpiScale))) * 0.36;
    glassRgb += hairline * lerp(0.65, 1.0, topBias);

    glassRgb = saturate(glassRgb);

    // Smoothly blend MainOpacity and SatOpacity across SDF proximity so fading droplet never pops
    float dM = EvalMainSdf(px);
    float dS = EvalSatSdf(px);
    float shapeOpacity;
    if (MorphKPx > 0.01)
    {
        float blendT = smoothstep(-MorphKPx, MorphKPx, dM - dS);
        shapeOpacity = lerp(saturate(MainOpacity), saturate(SatOpacity), blendT);
    }
    else
    {
        shapeOpacity = (dS < dM) ? saturate(SatOpacity) : saturate(MainOpacity);
    }
    float glassAlpha = coverage * shapeOpacity;

    float outAlpha = glassAlpha + shadowAlpha * (1.0 - glassAlpha);
    float3 outRgb = glassRgb * glassAlpha; // shadow rgb is (0,0,0)
    return float4(outRgb, outAlpha);
}
