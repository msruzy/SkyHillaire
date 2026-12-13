#version 450
#extension GL_GOOGLE_include_directive : enable

#include "../common/atmosphere_common.glsl"

layout(location = 0) in vec3 vWorldPos;
layout(location = 1) in vec3 vWorldNormal;
layout(location = 2) in vec2 vUv;
layout(location = 3) in vec4 vShadowCoord;

layout(location = 0) out vec4 outColor;

layout(std140, set = 0, binding = 0) uniform AtmoUbo {
    AtmosphereData uAtmo;
};

layout(std140, set = 0, binding = 1) uniform SceneCameraUbo {
    mat4 uViewProj;
    mat4 uLightViewProj;
    vec4 uCameraPos_pmremMaxMip;
    vec4 uSunLightColor_intensity;
    vec4 uMoonLightColor_intensity;
    vec4 uAmbientSky_intensity;
    vec4 uAmbientGround_pad;
} uScene;

layout(set = 0, binding = 2) uniform samplerCube uPmremCube;
layout(set = 0, binding = 3) uniform sampler2DShadow uShadowMap;

layout(push_constant) uniform ObjectPush {
    mat4 uModel;
    vec4 uBaseColor_roughness;
    vec4 uMaterialParams; // x = metallic, y = checkerScale, z = receiveShadow, w = pad
} uObj;

float DistributionGGX(vec3 N, vec3 H, float roughness)
{
    float a = roughness * roughness;
    float a2 = a * a;
    float NdotH = max(dot(N, H), 0.0);
    float denom = NdotH * NdotH * (a2 - 1.0) + 1.0;
    return a2 / max(PI * denom * denom, 1e-6);
}

float GeometrySchlickGGX(float NdotV, float roughness)
{
    float r = roughness + 1.0;
    float k = (r * r) / 8.0;
    return NdotV / max(NdotV * (1.0 - k) + k, 1e-6);
}

float GeometrySmith(vec3 N, vec3 V, vec3 L, float roughness)
{
    return GeometrySchlickGGX(max(dot(N, V), 0.0), roughness) *
           GeometrySchlickGGX(max(dot(N, L), 0.0), roughness);
}

vec3 FresnelSchlick(float cosTheta, vec3 F0)
{
    return F0 + (1.0 - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
}

vec3 FresnelSchlickRoughness(float cosTheta, vec3 F0, float roughness)
{
    return F0 + (max(vec3(1.0 - roughness), F0) - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
}

// Analytical Karis BRDF EnvDFG approximation
vec2 EnvBRDFApprox(float roughness, float NdotV)
{
    const vec4 c0 = vec4(-1.0, -0.0275, -0.572, 0.022);
    const vec4 c1 = vec4(1.0, 0.0425, 1.04, -0.04);
    vec4 r = roughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28 * NdotV)) * r.x + r.y;
    return vec2(-1.04, 1.04) * a004 + r.zw;
}

float SampleShadowPCF(vec4 shadowCoord)
{
    vec3 proj = shadowCoord.xyz / shadowCoord.w;
    vec2 uv = proj.xy * 0.5 + 0.5;
    if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0 || proj.z < 0.0 || proj.z > 1.0)
        return 1.0;

    vec2 texelSize = 1.0 / vec2(textureSize(uShadowMap, 0));
    float shadow = 0.0;
    float bias = 0.0012;
    for (int x = -1; x <= 1; x++)
    {
        for (int y = -1; y <= 1; y++)
        {
            shadow += texture(uShadowMap, vec3(uv + vec2(x, y) * texelSize, proj.z - bias));
        }
    }
    return shadow / 9.0;
}

vec3 EvalDirectionalLight(vec3 N, vec3 V, vec3 L, vec3 radiance, vec3 albedo, float metallic, float roughness, vec3 F0)
{
    float NdotL = max(dot(N, L), 0.0);
    if (NdotL <= 0.0) return vec3(0.0);

    vec3 H = normalize(V + L);
    float NDF = DistributionGGX(N, H, roughness);
    float G = GeometrySmith(N, V, L, roughness);
    vec3 F = FresnelSchlick(max(dot(H, V), 0.0), F0);

    vec3 spec = (NDF * G * F) / max(4.0 * max(dot(N, V), 0.0) * NdotL, 1e-4);
    vec3 kD = (1.0 - F) * (1.0 - metallic);
    return (kD * albedo / PI + spec) * radiance * NdotL;
}

void main()
{
    vec3 N = normalize(vWorldNormal);
    vec3 V = normalize(uScene.uCameraPos_pmremMaxMip.xyz - vWorldPos);
    float NdotV = max(dot(N, V), 0.0);

    vec3 albedo = uObj.uBaseColor_roughness.rgb;
    if (uObj.uMaterialParams.y > 0.0)
    {
        vec2 grid = floor(vWorldPos.xz * uObj.uMaterialParams.y);
        float chk = mod(grid.x + grid.y, 2.0);
        albedo *= mix(0.84, 1.0, chk);
    }

    float roughness = clamp(uObj.uBaseColor_roughness.a, 0.02, 1.0);
    float metallic = clamp(uObj.uMaterialParams.x, 0.0, 1.0);
    vec3 F0 = mix(vec3(0.04), albedo, metallic);

    // Direct sun & moon
    float shadow = uObj.uMaterialParams.z > 0.5 ? SampleShadowPCF(vShadowCoord) : 1.0;
    bool moonShadowCaster = uScene.uAmbientGround_pad.w > 0.5;
    float sunShadow = moonShadowCaster ? 1.0 : shadow;
    float moonShadow = moonShadowCaster ? shadow : 1.0;
    vec3 sunDir = normalize(uAtmo.sunDirection_sunDiscCos.xyz);
    vec3 moonDir = normalize(uAtmo.moonDirection_moonDiscCos.xyz);

    vec3 Lo = vec3(0.0);
    Lo += EvalDirectionalLight(N, V, sunDir, uScene.uSunLightColor_intensity.rgb * uScene.uSunLightColor_intensity.w, albedo, metallic, roughness, F0) * sunShadow;
    Lo += EvalDirectionalLight(N, V, moonDir, uScene.uMoonLightColor_intensity.rgb * uScene.uMoonLightColor_intensity.w, albedo, metallic, roughness, F0) * moonShadow;

    // PMREM IBL ambient
    float maxMip = uScene.uCameraPos_pmremMaxMip.w;
    vec3 R = reflect(-V, N);
    vec3 F = FresnelSchlickRoughness(NdotV, F0, roughness);
    vec3 kD = (1.0 - F) * (1.0 - metallic);

    vec3 irradiance = textureLod(uPmremCube, N, maxMip).rgb;
    vec3 diffuseIbl = irradiance * albedo;

    vec3 prefiltered = textureLod(uPmremCube, R, roughness * maxMip).rgb;
    vec2 brdf = EnvBRDFApprox(roughness, NdotV);
    vec3 specularIbl = prefiltered * (F * brdf.x + brdf.y);

    // SkyAmbient hemisphere fill (for stylized / blue-night grades)
    vec3 up = normalize(uAtmo.upVector_gradeW.xyz);
    float hemi = dot(N, up) * 0.5 + 0.5;
    vec3 hemiColor = mix(uScene.uAmbientGround_pad.rgb, uScene.uAmbientSky_intensity.rgb, hemi) * uScene.uAmbientSky_intensity.w;
    vec3 hemiDiffuse = kD * albedo * hemiColor;

    vec3 ambient = kD * diffuseIbl + specularIbl + hemiDiffuse;
    outColor = vec4(ambient + Lo, 1.0);
}
