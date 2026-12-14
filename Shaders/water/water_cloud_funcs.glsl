// Two-layer analytical clouds and solar disc with limb darkening
// Requires water_common.glsl and water_sky_funcs.glsl included beforehand

const mat2 CLOUD_ROT = mat2(0.8, 0.6, -0.6, 0.8);

float cloudFbm(vec2 p, float fp, int oct, float billow) {
    float s = 0.0;
    float a = 0.5;
    vec2 q = p;
    float f = 1.0;
    for (int i = 0; i < oct; i++) {
        float w = 1.0 - smoothstep(0.08, 0.28, fp * f);
        float n = gnoise(q);
        if (i >= 2) {
            n = mix(n, abs(n) * 2.0 - 0.38, billow);
        }
        s += a * n * w;
        q = CLOUD_ROT * q * 2.03 + vec2(13.1, 7.7);
        f *= 2.03;
        a *= 0.5;
    }
    return s;
}

float lowEdge(vec2 q, float fp, int oct) {
    float t = F.cloudP.w;
    vec2 p = q * 0.38 + vec2(t * 0.004, t * 0.0012);
    vec2 w = vec2(gnoise(p * 0.3 + vec2(1.7, 9.2)), gnoise(p * 0.3 + vec2(8.3, 2.8)));
    p += w * 1.4;
    float base = cloudFbm(p * vec2(1.0, 1.7), fp * 0.65, oct, 0.35) * 1.3 + 0.5;
    float large = gnoise(q * 0.05 + vec2(3.1, 1.3)) * 0.7;
    return base + large - (1.0 - F.cloudP.y);
}

float lowSoft(float fp) {
    return 0.38 + min(fp * 0.65, 1.0) * 0.3;
}

float lowDensity(vec2 q, float fp, int oct) {
    return clamp(lowEdge(q, fp, oct) / lowSoft(fp), 0.0, 1.0);
}

float highEdge(vec2 q, float fp, int oct) {
    float t = F.cloudP.w;
    vec2 p = CLOUD_ROT * (q * vec2(0.09, 0.20)) + vec2(t * 0.0015, 0.0);
    float n = cloudFbm(p, fp * 0.2, oct, 0.0) * 1.25 + 0.5;
    float big = gnoise(q * 0.012 + vec2(7.0, 3.0)) * 0.6;
    return n + big - (1.0 - F.atmo.z);
}

float highSoft(float fp) {
    return 0.85 + min(fp * 0.2, 1.0) * 0.3;
}

float highDensity(vec2 q, float fp, int oct) {
    return clamp(highEdge(q, fp, oct) / highSoft(fp), 0.0, 1.0);
}

struct CloudHit {
    float t;
    vec2 q;
    float mu;
    vec3 up;
};

CloudHit hitLayer(vec3 dir, float hc) {
    CloudHit h;
    vec3 ro = vec3(0.0, camR(), 0.0);
    h.t = raySphere(ro, dir, RG + hc).y;
    vec3 p = ro + dir * h.t;
    h.up = p / length(p);
    h.q = p.xz + F.camPos.xz * 0.001;
    h.mu = max(dot(h.up, dir), 0.03);
    return h;
}

vec4 shadeLayer(vec3 dir, CloudHit h, float hc, float d, float s1, float s2, float s3, float sigma, float g) {
    float tau = d * sigma / h.mu;
    float alpha = 1.0 - exp(-tau);
    float tauS = (d * 0.5 + s1 * 0.6 + s2 + s3 * 0.7) * sigma * 0.55;
    float Ts = exp(-tauS);
    vec3 sunC = sampleTrans(RG + hc, dot(h.up, F.sunDir.xyz)) * F.sunDir.w;
    float cosT = dot(dir, F.sunDir.xyz);
    float ph = mix(phaseHG(cosT, g), phaseHG(cosT, -0.2), 0.25);
    float fwd = smoothstep(-0.2, 0.7, cosT);
    vec3 single = sunC * Ts * ph * mix(alpha * 0.55, tau * exp(-tau) * 2.2, fwd) * 3.0;
    float rim = clamp((d - s1) * 2.5, 0.0, 1.0);
    float toward = smoothstep(-0.3, 0.9, cosT);
    vec3 ms = sunC * (0.025 + 0.22 * rim) * mix(1.0, Ts, 0.5) * alpha * (0.25 + 0.75 * toward);
    vec3 amb = (skyAtmo(normalize(vec3(dir.x, 0.03, dir.z))) * 0.26 + skyAtmo(vec3(0.0, 1.0, 0.0)) * 0.42) *
               alpha * (1.0 - 0.35 * d);
    return vec4(single + ms + amb, alpha);
}

vec4 cloudLayers(vec3 dir, float pixAng, vec2 aa, out float sunT) {
    sunT = 1.0;
    if (dir.y <= 0.0) return vec4(0.0);
    vec2 sxz = F.sunDir.xz / max(length(F.sunDir.xz), 1e-4);

    vec4 lo = vec4(0.0);
    float loVis = 1.0;
    if (F.cloudP.y > 0.001) {
        float hc = F.cloudP.x;
        CloudHit h = hitLayer(dir, hc);
        float far = 1.0 - smoothstep(18.0, 36.0, h.t);
        if (far > 0.0) {
            float fp = h.t * pixAng / h.mu;
            float e = lowEdge(h.q, fp, 7);
            float d = clamp(e / lowSoft(fp), 0.0, 1.0) * far;
            if (d > 0.002) {
                float s1 = lowDensity(h.q + sxz * 0.08, fp, 5) * far;
                float s2 = lowDensity(h.q + sxz * 0.25, fp, 4) * far;
                float s3 = lowDensity(h.q + sxz * 0.6, fp, 3) * far;
                lo = shadeLayer(dir, h, hc, d, s1, s2, s3, F.cloudP.z, 0.75);
                float aw = (aa.x >= 0.0) ? aa.x : (fp * 0.38 * 2.5);
                lo *= smoothstep(0.0, aw * 1.5 + 1e-6, e);
                loVis = exp(-h.t * 0.02 * (0.6 + 0.4 * F.atmo.x));
            }
        }
    }

    vec4 hi = vec4(0.0);
    float hiVis = 1.0;
    if (F.atmo.z > 0.001) {
        float hc = 4.5;
        CloudHit h = hitLayer(dir, hc);
        float far = 1.0 - smoothstep(30.0, 70.0, h.t);
        if (far > 0.0) {
            float fp = h.t * pixAng / h.mu;
            float e = highEdge(h.q, fp, 6);
            float d = clamp(e / highSoft(fp), 0.0, 1.0) * far;
            if (d > 0.002) {
                float s1 = highDensity(h.q + sxz * 0.15, fp, 4) * far;
                float s2 = highDensity(h.q + sxz * 0.5, fp, 3) * far;
                hi = shadeLayer(dir, h, hc, d, s1, s2, s2, F.atmo.w, 0.80);
                float aw = (aa.y >= 0.0) ? aa.y : (fp * 0.2 * 2.5);
                hi *= smoothstep(0.0, aw * 1.5 + 1e-6, e);
                hiVis = exp(-h.t * 0.010 * (0.6 + 0.4 * F.atmo.x));
            }
        }
    }

    sunT = (1.0 - lo.a) * (1.0 - hi.a);
    vec3 col = lo.rgb * loVis + hi.rgb * hiVis * (1.0 - lo.a);
    float hidden = lo.a * loVis + hi.a * hiVis * (1.0 - lo.a);
    return vec4(col, hidden);
}

vec3 sunDisk(vec3 dir) {
    float c = dot(dir, F.sunDir.xyz);
    float ang = sqrt(max(2.0 * (1.0 - c), 0.0));
    float pix = F.screen.w * 2.0 * length(F.camUp.xyz) * 0.75;
    float edge = 1.0 - smoothstep(SUN_ANG_R - pix, SUN_ANG_R + pix, ang);
    if (edge <= 0.0) return vec3(0.0);
    float x = min(ang / SUN_ANG_R, 1.0);
    float mu = sqrt(max(1.0 - x * x, 0.0));
    vec3 limb = vec3(1.0) - vec3(0.397, 0.503, 0.652) * (1.0 - mu);
    float rad = F.sunDir.w / (PI * SUN_ANG_R * SUN_ANG_R);
    return rad * limb * edge * sampleTrans(camR(), max(dir.y, -0.01));
}

vec3 skyRadiance(vec3 dirIn, bool withSun, float pixAng) {
    vec3 dir = dirIn;
    dir.y = max(dir.y, 0.0005);
    dir = normalize(dir);
    vec3 L = skyAtmo(dir);
    float sunT = 1.0;
    vec4 cl = cloudLayers(dir, pixAng, vec2(-1.0), sunT);
    L = L * (1.0 - cl.a) + cl.rgb;
    if (withSun) L += sunDisk(dir) * sunT;
    return L;
}
