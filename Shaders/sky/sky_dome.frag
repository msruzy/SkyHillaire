#version 450
#extension GL_GOOGLE_include_directive : enable

#include "../common/atmosphere_common.glsl"

layout(location = 0) in vec3 vWorldRay;
layout(location = 0) out vec4 outColor;

layout(std140, set = 0, binding = 0) uniform AtmoUbo {
    AtmosphereData uAtmo;
};

layout(set = 0, binding = 2) uniform sampler2D uTransmittanceLut;
layout(set = 0, binding = 3) uniform sampler2D uMultiScatterLut;
layout(set = 0, binding = 4) uniform sampler2D uSkyViewLut;
layout(set = 0, binding = 5) uniform sampler3D uGradeColorize;
layout(set = 0, binding = 6) uniform sampler3D uGradeFillGain;
layout(set = 0, binding = 7) uniform sampler2D uMilkyWayTex;
layout(set = 0, binding = 8) uniform samplerCube uSkyCube;

void main()
{
    vec3 viewDir = normalize(vWorldRay);
    vec3 upVec = normalize(uAtmo.upVector_gradeW.xyz);
    vec3 sunDir = normalize(uAtmo.sunDirection_sunDiscCos.xyz);

    if (uAtmo.absorptionTentExtra.w > 0.5)
    {
        float vy = dot(viewDir, upVec);
        if (vy < 0.0)
            viewDir = normalize(viewDir - upVec * (2.0 * vy));
    }

    float bottomRadius = uAtmo.mieAbsorption_bottomRadius.w;
    float topRadius = uAtmo.absorptionExtinction_topRadius.w;
    float viewHeight = max(uAtmo.absorptionTentExtra.z, bottomRadius + 0.01);

    float viewZenithCosAngle = clamp(dot(viewDir, upVec), -1.0, 1.0);
    float lightViewCosAngle = computeLightViewCosAngle(viewDir, upVec, sunDir);

    vec3 camPosKm = upVec * viewHeight;
    float tPlanet = raySphereIntersectNearest(camPosKm, viewDir, vec3(0.0), bottomRadius);
    bool intersectsGround = tPlanet >= 0.0;
    float skyMask = intersectsGround ? 0.0 : 1.0;

    float luminanceScale = uAtmo.absorptionTentExtra.y;
    vec2 skyViewSize = vec2(textureSize(uSkyViewLut, 0));

    float blendStart = topRadius - 20.0;
    float blendEnd = topRadius + 20.0;

    vec2 lutUv = skyViewLutParamsToUv(intersectsGround, viewZenithCosAngle, lightViewCosAngle, viewHeight, bottomRadius, skyViewSize);
    vec3 lutColor = textureLod(uSkyViewLut, lutUv, 0.0).rgb * luminanceScale;

    vec3 skyColor = lutColor;
    if (viewHeight > blendStart)
    {
        vec3 startPos = camPosKm;
        vec3 rayColor = vec3(0.0);
        if (moveToTopAtmosphere(startPos, viewDir, topRadius))
        {
            RaymarchResult res = integrateScatteredLuminance(
                startPos, viewDir, sunDir, uAtmo, uTransmittanceLut, uMultiScatterLut,
                30.0, true, true, -1.0, 0.3, false);
            rayColor = res.L * luminanceScale;
        }
        float blendT = smoothstep(blendStart, blendEnd, viewHeight);
        skyColor = mix(lutColor, rayColor, blendT);
    }

    skyColor *= uAtmo.sunColor_sunDiscCosInner.xyz;

    if (uAtmo.sunDiscParams.w > 0.5)
    {
        skyColor = applySkyGrade(skyColor, viewZenithCosAngle, lightViewCosAngle, uAtmo, uGradeColorize, uGradeFillGain, 1.0);
    }

    skyColor *= uAtmo.skyLuminanceFactor_milkyWayIntensity.xyz;

    vec2 tUv = transmittanceLutParamsToUv(viewHeight, viewZenithCosAngle, bottomRadius, topRadius);
    vec3 tToSpace = viewHeight < topRadius ? textureLod(uTransmittanceLut, tUv, 0.0).rgb : vec3(1.0);

    // Milky Way glow
    float milkyWayIntensity = uAtmo.skyLuminanceFactor_milkyWayIntensity.w;
    if (milkyWayIntensity > 0.0 && skyMask > 0.0)
    {
        vec2 galUv = equirectUV(mat3(uAtmo.milkyWayMatrix) * viewDir);
        vec3 glow = textureLod(uMilkyWayTex, galUv, 0.0).rgb * tToSpace * milkyWayIntensity;
        float ratio = luminanceRec709(glow) / (uAtmo.nightParams.y * luminanceRec709(skyColor) + 1e-12);
        float visible = smoothstep(-3.0, 3.0, log2(max(ratio, 1e-12)));
        skyColor += glow * visible * skyMask;
    }

    // Sun disc with physical atmospheric limb reddening
    float cosSun = dot(viewDir, sunDir);
    float sunAngularMask = smoothstep(uAtmo.sunDirection_sunDiscCos.w, uAtmo.sunColor_sunDiscCosInner.w, cosSun);
    float sunDiscMask = sunAngularMask * uAtmo.sunDiscParams.x * uAtmo.sunDiscParams.z * skyMask;
    vec3 sunContribution = tToSpace * sunDiscMask * uAtmo.sunDiscParams.y * uAtmo.sunColor_sunDiscCosInner.xyz;

    // Moon disc with optional phase shading & daylight contrast adaptation
    vec3 moonDir = normalize(uAtmo.moonDirection_moonDiscCos.xyz);
    float moonCos = uAtmo.moonDirection_moonDiscCos.w;
    float cosMoon = dot(viewDir, moonDir);
    float moonMask = smoothstep(moonCos, moonCos + 0.00002, cosMoon) * uAtmo.moonFlags.x * uAtmo.moonFlags.y * skyMask;
    vec3 moonRadiance = tToSpace * uAtmo.moonColor_moonIntensity.xyz * uAtmo.moonColor_moonIntensity.w;

    if (moonMask > 0.0 && uAtmo.moonFlags.w > 0.5)
    {
        // Local tangent frame on the moon disc for phase terminator
        vec3 axis = abs(dot(moonDir, vec3(0.0, 1.0, 0.0))) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
        vec3 mRight = normalize(cross(axis, moonDir));
        vec3 mUp = cross(moonDir, mRight);
        float radiusTan = tan(acos(clamp(moonCos, -1.0, 1.0)));
        vec2 p = vec2(dot(viewDir, mRight), dot(viewDir, mUp)) / max(radiusTan * cosMoon, 1e-6);
        float r2 = dot(p, p);
        float z = sqrt(max(1.0 - r2, 0.0));
        float angle = uAtmo.moonFlags.z * 2.0 * PI;
        float lit = p.x * sin(angle) - z * cos(angle);
        float aa = max(fwidth(lit), 1e-4);
        moonMask *= smoothstep(-aa, aa, lit);
        if (cos(angle) > 0.999999) moonMask = 0.0;
    }

    if (moonMask > 0.0 && uAtmo.nightParams.x > 0.5)
    {
        vec3 skyRgb = textureLod(uSkyCube, viewDir, 0.0).rgb;
        float skyL = luminanceRec709(skyRgb);
        float day = smoothstep(sin(-6.0 * PI / 180.0), sin(10.0 * PI / 180.0), dot(sunDir, upVec));
        moonRadiance /= (1.0 + skyL * 5.0 * day);
        float contrast = luminanceRec709(moonRadiance) / max(skyL, 1e-4);
        moonMask *= mix(1.0, smoothstep(0.01, 0.08, contrast), day);
    }

    vec3 moonContribution = moonRadiance * moonMask;
    outColor = vec4(skyColor + sunContribution + moonContribution, 1.0);
}
