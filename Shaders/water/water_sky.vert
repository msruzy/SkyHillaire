#version 450

layout(location = 0) out vec2 vNdc;

void main() {
    vec2 p = vec2((gl_VertexIndex << 1) & 2, gl_VertexIndex & 2) * 2.0 - 1.0;
    gl_Position = vec4(p, 0.0, 1.0);
    // Vulkan NDC Y=-1 is top of screen; map to +1 so vNdc.y * camUp points skyward
    vNdc = vec2(p.x, -p.y);
}
