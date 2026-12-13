#version 450

layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(set = 0, binding = 0) uniform sampler2D uHdrInput;

layout(push_constant) uniform TonemapPush {
    float uExposure;
    int uToneMapper; // 0 = ACES Filmic, 1 = AgX, 2 = Neutral, 3 = Linear Clamp
    float uDitherStrength;
    float uBits;
} uPush;

vec3 ACESFilmic(vec3 x)
{
    const float a = 2.51;
    const float b = 0.03;
    const float c = 2.43;
    const float d = 0.59;
    const float e = 0.14;
    return clamp((x * (a * x + b)) / (x * (c * x + d) + e), 0.0, 1.0);
}

// Khronos PBR Neutral tone mapper
vec3 PBRNeutral(vec3 color)
{
    const float startCompression = 0.8 - 0.04;
    const float desaturation = 0.15;
    float x = min(color.r, min(color.g, color.b));
    float offset = x < 0.08 ? x - 6.25 * x * x : 0.04;
    color -= offset;
    float peak = max(color.r, max(color.g, color.b));
    if (peak < startCompression) return color;
    float d = 1.0 - startCompression;
    float newPeak = 1.0 - d * d / (peak + d - startCompression);
    color *= newPeak / peak;
    float g = 1.0 - 1.0 / (desaturation * (peak - newPeak) + 1.0);
    return mix(color, vec3(newPeak), g);
}

// AgX approximation (Troy Sobotka / Blender)
vec3 AgX(vec3 val)
{
    const mat3 agxMat = mat3(
        0.842479062253094, 0.0423282422610123, 0.0423756549057051,
        0.0784335999999992, 0.878468636469772, 0.0784336,
        0.0792237451477643, 0.0791661274605434, 0.879142973793104);
    const mat3 agxInv = mat3(
         1.19687900512017, -0.0528968517574562, -0.0529716355144438,
        -0.0980208811401368, 1.15190312990417, -0.0980434501171241,
        -0.0990297440797205, -0.0989611768448433, 1.15107367264116);

    val = agxMat * max(val, vec3(0.0));
    const float minEv = -12.47393;
    const float maxEv = 4.026069;
    val = clamp(log2(max(val, vec3(1e-6))), vec3(minEv), vec3(maxEv));
    val = (val - minEv) / (maxEv - minEv);
    vec3 x2 = val * val;
    vec3 x4 = x2 * x2;
    val = + 15.5 * x4 * x2 - 40.14 * x4 * val + 31.96 * x4 - 6.868 * x2 * val + 0.4298 * x2 + 0.1191 * val - 0.00232;
    return clamp(agxInv * val, 0.0, 1.0);
}

vec3 linearToSrgb(vec3 c)
{
    vec3 lo = c * 12.92;
    vec3 hi = 1.055 * pow(max(c, vec3(0.0)), vec3(1.0 / 2.4)) - 0.055;
    return mix(lo, hi, step(vec3(0.0031308), c));
}

void main()
{
    vec4 hdr = textureLod(uHdrInput, vUv, 0.0);
    vec3 col = hdr.rgb * uPush.uExposure;

    if (uPush.uToneMapper == 0)
        col = ACESFilmic(col);
    else if (uPush.uToneMapper == 1)
        col = AgX(col);
    else if (uPush.uToneMapper == 2)
        col = PBRNeutral(col);
    else
        col = clamp(col, 0.0, 1.0);

    vec3 encoded = linearToSrgb(col);

    // Jimenez 2014 interleaved gradient noise -> triangular ±1 LSB dither (dither.ts)
    float u = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
    float r = u * 2.0 - 1.0;
    float tri = sign(r) * (1.0 - sqrt(max(1.0 - abs(r), 0.0)));
    float lsb = uPush.uDitherStrength / (pow(2.0, uPush.uBits) - 1.0);

    outColor = vec4(clamp(encoded + tri * lsb, 0.0, 1.0), 1.0);
}
