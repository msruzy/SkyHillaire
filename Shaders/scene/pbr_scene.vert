#version 450

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec2 inUv;

layout(std140, set = 0, binding = 1) uniform SceneCameraUbo {
    mat4 uViewProj;
    mat4 uLightViewProj;
    vec4 uCameraPos_pmremMaxMip;
    vec4 uSunLightColor_intensity;
    vec4 uMoonLightColor_intensity;
    vec4 uAmbientSky_intensity;
    vec4 uAmbientGround_pad;
} uScene;

layout(push_constant) uniform ObjectPush {
    mat4 uModel;
    vec4 uBaseColor_roughness; // rgb = linear color, a = roughness
    vec4 uMaterialParams;      // x = metallic, y = checkerScale, z = receiveShadow, w = pad
} uObj;

layout(location = 0) out vec3 vWorldPos;
layout(location = 1) out vec3 vWorldNormal;
layout(location = 2) out vec2 vUv;
layout(location = 3) out vec4 vShadowCoord;

void main()
{
    vec4 worldPos = uObj.uModel * vec4(inPosition, 1.0);
    vWorldPos = worldPos.xyz;
    vWorldNormal = normalize(mat3(uObj.uModel) * inNormal);
    vUv = inUv;
    vShadowCoord = uScene.uLightViewProj * worldPos;
    gl_Position = uScene.uViewProj * worldPos;
}
