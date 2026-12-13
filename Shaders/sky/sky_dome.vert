#version 450

layout(std140, set = 0, binding = 1) uniform CameraUbo {
    mat4 uInvProj;
    mat4 uCameraWorld;
    vec4 uCameraPosKm_kmPerSlice;
    vec4 uDepthParams;
} uCam;

layout(location = 0) out vec3 vWorldRay;

void main()
{
    vec2 uv = vec2((gl_VertexIndex << 1) & 2, gl_VertexIndex & 2);
    vec2 ndc = uv * 2.0 - 1.0;

    // Put sky on the far plane (depth = 1.0)
    gl_Position = vec4(ndc, 1.0, 1.0);

    vec4 viewPos = uCam.uInvProj * vec4(ndc, 1.0, 1.0);
    vec3 viewDir = viewPos.xyz / viewPos.w;
    vWorldRay = (uCam.uCameraWorld * vec4(viewDir, 0.0)).xyz;
}
