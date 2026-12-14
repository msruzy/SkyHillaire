#version 450
#extension GL_GOOGLE_include_directive : enable

#include "water_common.glsl"

layout(location = 0) in vec3 vRel;
layout(location = 1) in vec2 vXz;
layout(location = 2) in float vHeight;

layout(location = 0) out vec4 outColor;

layout(std140, set = 0, binding = 0) uniform FrameUbo {
    FrameData F;
};

layout(set = 0, binding = 1) uniform sampler2D transLUT;
layout(set = 0, binding = 2) uniform sampler2D skyLUT;
layout(set = 0, binding = 3) uniform sampler2DArray dispTex;
layout(set = 0, binding = 4) uniform sampler2DArray derivTex;
layout(set = 0, binding = 5) uniform sampler2DArray momTex;
layout(set = 0, binding = 6) uniform sampler2D foamTex;
layout(set = 0, binding = 7) uniform samplerCube envCube;
layout(set = 0, binding = 8) uniform sampler2DArray foamWorld;

layout(std430, set = 0, binding = 9) readonly buffer SunVisBuffer {
    float sunVis[4];
};

#include "water_sky_funcs.glsl"

float fresnelWater(float c) {
    float x = 1.0 - clamp(c, 0.0, 1.0);
    float x2 = x * x;
    return 0.02 + 0.98 * x2 * x2 * x;
}

float lambdaSmith(vec3 w, vec3 cov) {
    float xz2 = max(dot(w.xz, w.xz), 1e-8);
    float il = inversesqrt(xz2);
    vec2 az = w.xz * il;
    float sig2 = az.x * az.x * cov.x + az.y * az.y * cov.y + 2.0 * az.x * az.y * cov.z;
    float cotT = w.y * il;
    float a = max(cotT, 1e-3) / sqrt(2.0 * max(sig2, 1e-7));
    if (a >= 1.6) return 0.0;
    return (1.0 - 1.259 * a + 0.396 * a * a) / (3.535 * a + 2.181 * a * a);
}

float foamPattern(vec2 xz, float t) {
    float a = texture(foamTex, xz * 0.23 + vec2(0.013, 0.0) * t).r;
    float b = texture(foamTex, xz * 0.71 + vec2(0.37, 0.71)).g;
    return a * 0.78 + b * 0.22;
}

void main() {
    vec2 xz = vXz;
    vec2 s = vec2(0.0);
    float jxx = 0.0;
    float jzz = 0.0;
    float jxz = 0.0;
    vec3 cov = vec3(0.0);

    // wind gusts ("cat's paws")
    float gustN = texture(foamTex, xz * 0.011 + F.windP[0].xy * (F.camPos.w * 0.0004)).b;
    float gust = mix(0.35, 1.2, smoothstep(0.3, 0.72, gustN));

    for (uint c = 0u; c < WATER_CASCADES; c++) {
        vec2 uv = xz * F.cascInvL[c >> 2u][int(c & 3u)];
        float gk = (c >= 3u) ? mix(1.0, gust, (c >= 4u) ? 1.0 : 0.5) : 1.0;
        vec3 coord = vec3(uv, float(c));
        vec4 dv = texture(derivTex, coord) * gk;
        vec4 mv = texture(momTex, coord) * (gk * gk);
        vec4 av = texture(dispTex, coord) * gk;
        s += dv.xy;
        jxx += dv.z;
        jzz += dv.w;
        jxz += av.w;
        cov += vec3(max(mv.x - dv.x * dv.x, 0.0), max(mv.y - dv.y * dv.y, 0.0), mv.z - dv.x * dv.y);
    }

    float dist = length(vRel);
    vec3 V = -vRel / dist;
    vec3 Ld = F.sunDir.xyz;

    float unres = F.waterCol.w + 0.0035 * smoothstep(30.0, 500.0, dist);
    cov.x += unres;
    cov.y += unres;

    float jx = max(1.0 + jxx, 0.15);
    float jz = max(1.0 + jzz, 0.15);
    vec2 sl = vec2(s.x / jx, s.y / jz);
    vec3 nrm = normalize(vec3(-sl.x, 1.0, -sl.y));

    vec2 dsx = dFdx(sl);
    vec2 dsy = dFdy(sl);
    vec3 aa = vec3(dsx.x * dsx.x + dsy.x * dsy.x, dsx.y * dsx.y + dsy.y * dsy.y, dsx.x * dsx.y + dsy.x * dsy.y) * 0.5;
    cov += aa * min(1.0, 0.03 / max(max(aa.x, aa.y), 1e-8));

    float J = (1.0 + jxx) * (1.0 + jzz) - jxz * jxz;
    vec3 sunE = sunIlluminance() * sunVis[0];
    vec3 skyUp = textureLod(envCube, vec3(0.0, 1.0, 0.0), WATER_ENV_MAXMIP).rgb;
    vec3 skyHemi = skyUp * 0.4 + 0.15 * (
        textureLod(envCube, vec3( 0.94, 0.34,  0.00), WATER_ENV_MAXMIP - 1.0).rgb +
        textureLod(envCube, vec3(-0.94, 0.34,  0.00), WATER_ENV_MAXMIP - 1.0).rgb +
        textureLod(envCube, vec3( 0.00, 0.34,  0.94), WATER_ENV_MAXMIP - 1.0).rgb +
        textureLod(envCube, vec3( 0.00, 0.34, -0.94), WATER_ENV_MAXMIP - 1.0).rgb
    );
    vec3 skyN = textureLod(envCube, nrm, WATER_ENV_MAXMIP - 1.0).rgb;

    // sun glitter
    vec3 Hv = normalize(V + Ld);
    vec2 hs = -Hv.xz / max(Hv.y, 1e-3);
    vec2 dsl = hs - sl;
    float det = max(cov.x * cov.y - cov.z * cov.z, 1e-10);
    float e = (dsl.x * dsl.x * cov.y + dsl.y * dsl.y * cov.x - 2.0 * dsl.x * dsl.y * cov.z) / det;
    float pdf = exp(-0.5 * e) / (2.0 * PI * sqrt(det));
    float hy2 = Hv.y * Hv.y;
    float Dm = pdf / max(hy2 * hy2, 1e-6);
    float G = 1.0 / (1.0 + lambdaSmith(V, cov) + lambdaSmith(Ld, cov));
    float Fh = fresnelWater(dot(V, Hv));
    vec3 spec = sunE * (Fh * Dm * G / (4.0 * max(V.y, 0.02))) * step(0.0, Ld.y);

    // sky reflection with visible-facet normal tilt
    float sig = sqrt(max(cov.x + cov.y, 1e-6) * 0.5);
    vec3 vh = normalize(vec3(V.x, 0.0, V.z) + vec3(1e-5, 0.0, 0.0));
    float sigV = sqrt(max(vh.x * vh.x * cov.x + vh.z * vh.z * cov.y + 2.0 * vh.x * vh.z * cov.z, 1e-6));
    float aV = max(V.y, 1e-3) / max(sqrt(1.0 - V.y * V.y), 1e-3) / (1.4142 * sigV);
    float tilt = 0.32 * sigV * (1.0 - smoothstep(0.0, 2.5, aV));
    vec3 nV = normalize(nrm + vh * tilt);
    vec3 R = reflect(-V, nV);
    R.y = abs(R.y) * 0.4 + max(R.y, 0.0) * 0.6;
    R = normalize(R);
    float envLod = clamp(log2(max(2.0 * sig * WATER_ENV_TEXELS_PER_RAD, 1.0)), 0.0, WATER_ENV_MAXMIP);
    vec3 refl = textureLod(envCube, R, envLod).rgb;

    vec3 nF = normalize(mix(nrm, vec3(0.0, 1.0, 0.0), 0.45));
    float Fr = fresnelWater(max(dot(nF, V), 0.0));

    // water body scattering & backlit subsurface glow
    vec3 ambient = skyUp * 1.3 + skyN * 0.5;
    vec3 body = F.waterCol.rgb * (skyHemi * 1.6 + sunE * max(Ld.y, 0.0) * 0.8);
    float crest = clamp((vHeight - 0.05) / 0.9, 0.0, 1.0);
    float toSun = max(dot(Ld, -V), 0.0);
    float thin = pow(clamp(0.5 - 0.5 * dot(Ld, nrm), 0.0, 1.0), 3.0);
    float k1 = F.sssCol.w * crest * crest * pow(toSun, 4.0) * thin * exp(-dist / 600.0);
    body += F.sssCol.rgb * sunE * k1;

    // persistent world-space clipmap foam
    vec2 dc = abs(xz - F.camPos.xz);
    float cheb = max(dc.x, dc.y);
    float w0 = 1.0 - smoothstep(0.30 * F.lodP.z, 0.45 * F.lodP.z, cheb);
    float w1 = 1.0 - smoothstep(0.30 * F.lodP.w, 0.45 * F.lodP.w, cheb);
    vec4 fw0 = texture(foamWorld, vec3(xz / F.lodP.z, 0.0));
    vec4 fw1 = texture(foamWorld, vec3(xz / F.lodP.w, 1.0));
    vec4 fwl = mix(fw1, fw0, w0) * w1;
    float fresh = clamp((F.foamP.x - J) * F.foamP.y, 0.0, 1.0);
    float cover = clamp((max(fwl.r, fresh * (1.0 - w1 * 0.7)) + fwl.g * 0.6) * F.foamP.z, 0.0, 1.5);

    vec2 wd = F.windP[0].xy;
    vec2 ws = vec2(dot(xz, wd), dot(xz, vec2(-wd.y, wd.x)));
    float streak = texture(foamTex, ws * vec2(0.035, 0.11)).a;
    float freshK = clamp(fwl.g * 2.0 + fresh, 0.0, 1.0);
    cover *= mix(smoothstep(0.25, 0.75, streak) * 1.5, 1.0, freshK);

    float pat = foamPattern(xz, F.camPos.w);
    float fw = fwidth(pat) + 0.03;
    float soft = 0.04 + 0.14 * (1.0 - clamp(cover, 0.0, 1.0));
    float fm = smoothstep(1.0 - cover - fw - soft, 1.0 - cover + fw + soft, pat);
    float foamMask = clamp(fm * smoothstep(0.0, 0.5, cover), 0.0, 1.0) * (0.68 + 0.32 * smoothstep(0.3, 0.9, cover));
    foamMask = max(foamMask, smoothstep(0.35, 0.9, fwl.g) * smoothstep(0.25, 0.6, pat + 0.25) * 0.95);

    body += F.sssCol.rgb * (sunE * 0.05 + ambient * 0.35) * clamp(cover, 0.0, 1.0);
    body += vec3(0.10, 0.32, 0.30) * skyUp * fwl.g * 0.35;

    float bub = texture(foamTex, xz * 1.9 + vec2(0.21, 0.53)).g;
    vec3 foamAlb = vec3(0.82, 0.87, 0.92) * (0.78 + 0.3 * bub);
    vec3 foamAmb = skyHemi * 1.0 + skyN * 0.3;
    vec3 foamAmbN = mix(foamAmb, vec3(dot(foamAmb, vec3(0.2126, 0.7152, 0.0722))), 0.85);
    vec3 foamLit = foamAlb * (sunE * max(dot(nrm, Ld), 0.0) * 0.318 * 0.5 + foamAmbN * 1.55);

    if (F.post.w > 0.5) {
        if (F.post.w < 1.5) { outColor = vec4(cover, clamp(J * 0.5, 0.0, 1.0), w0 * 0.3, 1.0) * 0.2; return; }
        if (F.post.w > 2.5 && F.post.w < 3.5) { outColor = vec4(refl, 1.0); return; }
        if (F.post.w > 3.5 && F.post.w < 4.5) { outColor = vec4(vec3(Fr), 1.0) * 0.5; return; }
        if (F.post.w > 4.5 && F.post.w < 5.5) { outColor = vec4(body * (1.0 - Fr), 1.0); return; }
        if (F.post.w > 5.5 && F.post.w < 6.5) { outColor = vec4(foamLit, 1.0); return; }
        if (F.post.w > 6.5 && F.post.w < 7.5) { outColor = vec4(skyUp, 1.0); return; }
        outColor = vec4(fwl.r, fwl.g, fresh, 1.0) * 0.2;
        return;
    }

    vec3 col = body * (1.0 - Fr) + refl * Fr + spec;
    col = mix(col, foamLit, foamMask * 0.95);

    vec3 T = exp(-max(F.fogExt.rgb, vec3(F.fogExt.w)) * dist);
    vec3 hz = normalize(vec3(-V.x, 0.002, -V.z));
    vec3 fogCol = skyAtmo(hz);
    col = col * T + fogCol * (1.0 - T);

    outColor = vec4(col, 1.0);
}
