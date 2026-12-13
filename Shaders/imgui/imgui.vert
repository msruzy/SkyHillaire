#version 450

layout(location = 0) in vec2 inPos;
layout(location = 1) in vec2 inUv;
layout(location = 2) in vec4 inColor;

layout(push_constant) uniform PushConstants {
    vec2 uScale;
    vec2 uTranslate;
} uPush;

layout(location = 0) out vec2 vUv;
layout(location = 1) out vec4 vColor;

void main()
{
    vUv = inUv;
    vColor = inColor;
    gl_Position = vec4(inPos * uPush.uScale + uPush.uTranslate, 0.0, 1.0);
}
