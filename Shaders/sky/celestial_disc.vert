#version 450

layout(std140, set = 0, binding = 1) uniform CameraUbo {
    mat4 uInvProj;
    mat4 uCameraWorld;
    vec4 uCameraPosKm_kmPerSlice;
    vec4 uDepthParams;
} uCam;

layout(push_constant) uniform DiscPush {
    mat4 uViewProjNoTrans;
    vec4 uDir_cos;
} uDisc;

layout(location = 0) out vec3 vWorldRay;
layout(location = 1) out vec2 vLocalUv;

const vec2 QUAD_POS[6] = vec2[6](
    vec2(-1.0, -1.0), vec2(1.0, -1.0), vec2(1.0, 1.0),
    vec2(-1.0, -1.0), vec2(1.0, 1.0), vec2(-1.0, 1.0)
);

void main()
{
    vec3 dir = normalize(uDisc.uDir_cos.xyz);
    vec3 axis = abs(dot(dir, vec3(0.0, 1.0, 0.0))) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
    vec3 right = normalize(cross(axis, dir));
    vec3 up = cross(dir, right);

    float radius = tan(acos(clamp(uDisc.uDir_cos.w, -1.0, 1.0)));
    vec2 p = QUAD_POS[gl_VertexIndex];
    vec3 ray = dir + right * (p.x * radius) + up * (p.y * radius);

    vWorldRay = ray;
    vLocalUv = p * 0.5 + 0.5;
    vec4 clip = uDisc.uViewProjNoTrans * vec4(ray, 0.0);
    gl_Position = vec4(clip.xy, clip.w, clip.w);
}
