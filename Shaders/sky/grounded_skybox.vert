#version 450

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec2 inUv;

layout(push_constant) uniform GroundedSkyboxPush {
    mat4 uViewProj;
    vec4 uCameraPos; // xyz = camera world pos (m), w = unused
    vec4 uParams;    // x = heightM, y = radiusM, z = reflective (0/1), w = exposure
} uPush;

layout(location = 0) out vec3 vLocalPos;
layout(location = 1) out vec3 vWorldPos;

// Exact vertex deformation from pmndrs/sky/src/sky/GroundedSkybox.ts
void main()
{
    float height = max(uPush.uParams.x, 0.01);
    float radius = max(uPush.uParams.y, 1.0);
    vec3 p = inPosition * radius;

    float y1 = -height * 1.5;
    if (p.y < 0.0)
    {
        float f = (p.y < y1)
            ? (-height / p.y)
            : (1.0 - (p.y * p.y) / (3.0 * y1 * y1));
        p *= f;
    }

    vec3 worldPos = vec3(uPush.uCameraPos.x + p.x, height + p.y, uPush.uCameraPos.z + p.z);
    vLocalPos = p;
    vWorldPos = worldPos;
    gl_Position = uPush.uViewProj * vec4(worldPos, 1.0);
}
