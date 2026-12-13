#version 450

layout(location = 0) in vec3 vLocalPos;
layout(location = 1) in vec3 vWorldPos;
layout(location = 0) out vec4 outColor;

layout(set = 0, binding = 0) uniform samplerCube uSkyCube;

layout(push_constant) uniform GroundedSkyboxPush {
    mat4 uViewProj;
    vec4 uCameraPos; // xyz = camera world pos (m), w = unused
    vec4 uParams;    // x = heightM, y = radiusM, z = reflective (0/1), w = exposure
} uPush;

// Exact projection + optional reflective disc from pmndrs/sky/src/sky/GroundedSkybox.ts
void main()
{
    vec3 directDir = normalize(vLocalPos);
    vec3 viewDir = normalize(vWorldPos - uPush.uCameraPos.xyz);
    vec3 reflectedDir = reflect(viewDir, vec3(0.0, 1.0, 0.0));
    bool isDisc = vLocalPos.y < 0.0;
    vec3 dir = (uPush.uParams.z > 0.5 && isDisc) ? reflectedDir : directDir;

    vec3 col = textureLod(uSkyCube, dir, 0.0).rgb * uPush.uParams.w;
    outColor = vec4(col, 1.0);
}
