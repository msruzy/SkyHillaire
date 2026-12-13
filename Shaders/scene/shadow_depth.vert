#version 450

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec2 inUv;

layout(push_constant) uniform ShadowPush {
    mat4 uLightViewProj;
    mat4 uModel;
} uPush;

void main()
{
    gl_Position = uPush.uLightViewProj * (uPush.uModel * vec4(inPosition, 1.0));
}
