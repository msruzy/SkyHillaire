// Shared constants, Frame UBO layout, atmosphere helpers, and gradient/periodic noise
// Ported from html-water-effect (common.js) to GLSL #version 450

const float PI = 3.1415926535897932;
const float RG = 6360.0;
const float RT = 6460.0;
const vec3 RAY_S = vec3(5.802e-3, 13.558e-3, 33.1e-3);
const float MIE_S = 3.996e-3;
const float MIE_E = 4.40e-3;
const vec3 OZO_A = vec3(0.650e-3, 1.881e-3, 0.085e-3);
const float SUN_ANG_R = 0.004675;
const float TRANS_W = 256.0;
const float TRANS_H = 64.0;
const float MS_SIZE = 32.0;

const float WATER_SKY_W = 256.0;
const float WATER_SKY_H = 144.0;
const float WATER_ENV_SIZE = 256.0;
const float WATER_ENV_MAXMIP = 8.0; // ENV_MIPS - 1 (256 -> 9 mips -> maxMip = 8)
const float WATER_ENV_TEXELS_PER_RAD = 256.0 / 1.57079632679;
const float WATER_TEX_N = 256.0;
const float WATER_LOGN = 8.0;
const uint WATER_CASCADES = 6u;

struct FrameData {
    mat4 viewProj;     // camera-relative view-projection (reverse-Z, infinite)
    vec4 camPos;       // xyz metres, w = time (s)
    vec4 camRight;     // xyz * tan(fovX/2)
    vec4 camUp;        // xyz * tan(fovY/2)
    vec4 camFwd;       // xyz
    vec4 sunDir;       // xyz towards sun, w = solar illuminance scale
    vec4 screen;       // w, h, 1/w, 1/h
    vec4 cascL[2];     // cascade patch sizes (m), index [c>>2][c&3]
    vec4 cascInvL[2];
    vec4 windP[2];     // [0].xy = wind direction (unit), [0].z = wind speed
    vec4 lodP;         // CDLOD base range, grid quads per node, foam level 0 size, foam level 1 size
    vec4 post;         // exposure, bloom strength, frame index, debug view mode
    vec4 atmo;         // haze (mie multiplier), camera altitude km, veil coverage, veil density
    vec4 waterCol;     // body scatter colour rgb, unresolved slope variance
    vec4 sssCol;       // sss colour rgb, sss strength
    vec4 foamP;        // J threshold, J gain, foam intensity, lace sharpness
    vec4 fogExt;       // rgb extinction per metre near sea level, marine haze floor
    vec4 cloudP;       // altitude km, coverage, optical density, wind time
};

struct Medium {
    vec3 ext;
    vec3 rayS;
    float mieS;
};

Medium medium(float h, float haze) {
    float hh = max(h, 0.0);
    float dR = exp(-hh / 8.0);
    float dM = exp(-hh / 1.2);
    float dO = max(0.0, 1.0 - abs(hh - 25.0) / 15.0);
    Medium m;
    m.rayS = RAY_S * dR;
    m.mieS = MIE_S * dM * haze;
    m.ext = m.rayS + vec3(MIE_E * dM * haze) + OZO_A * dO;
    return m;
}

vec2 raySphere(vec3 ro, vec3 rd, float R) {
    float l = length(ro);
    float b = dot(ro, rd);
    float c = (l - R) * (l + R);
    float d = b * b - c;
    if (d < 0.0) return vec2(-1.0, -1.0);
    float s = sqrt(d);
    return vec2(-b - s, -b + s);
}

float rhoOf(float r) {
    return sqrt(max(0.0, (r - RG) * (r + RG)));
}

vec2 transRMuToUV(float r, float mu) {
    float H = sqrt(RT * RT - RG * RG);
    float rho = rhoOf(r);
    float disc = r * r * (mu * mu - 1.0) + RT * RT;
    float d = max(0.0, -r * mu + sqrt(max(disc, 0.0)));
    float dMin = RT - r;
    float dMax = rho + H;
    float x = (d - dMin) / (dMax - dMin);
    float y = rho / H;
    return vec2(x, y);
}

vec2 transUVToRMu(vec2 uv) {
    float H = sqrt(RT * RT - RG * RG);
    float rho = H * uv.y;
    float r = sqrt(rho * rho + RG * RG);
    float dMin = RT - r;
    float dMax = rho + H;
    float d = dMin + uv.x * (dMax - dMin);
    float mu = 1.0;
    if (d > 0.0) mu = (H * H - rho * rho - d * d) / (2.0 * r * d);
    return vec2(r, clamp(mu, -1.0, 1.0));
}

float fromUnitToSubUvs(float u, float res) {
    return (u + 0.5 / res) * (res / (res + 1.0));
}

float fromSubUvsToUnit(float u, float res) {
    return (u - 0.5 / res) * (res / (res - 1.0));
}

float phaseRayleigh(float c) {
    return 3.0 / (16.0 * PI) * (1.0 + c * c);
}

float phaseMie(float c, float g) {
    float g2 = g * g;
    return 3.0 / (8.0 * PI) * ((1.0 - g2) * (1.0 + c * c)) /
           ((2.0 + g2) * pow(max(1.0 + g2 - 2.0 * g * c, 1e-4), 1.5));
}

float phaseHG(float c, float g) {
    float g2 = g * g;
    return (1.0 - g2) / (4.0 * PI * pow(max(1.0 + g2 - 2.0 * g * c, 1e-4), 1.5));
}

bool sunBelowHorizon(float r, float mu) {
    return mu < -rhoOf(r) / r;
}

uint pcgHash(uint v) {
    uint s = v * 747796405u + 2891336453u;
    uint w = ((s >> ((s >> 28u) + 4u)) ^ s) * 277803737u;
    return (w >> 22u) ^ w;
}

vec2 hashGrad(ivec2 i) {
    uint h = pcgHash(uint(i.x) * 1664525u + pcgHash(uint(i.y) + 1013904223u));
    float a = float(h) * (6.28318530718 / 4294967296.0);
    return vec2(cos(a), sin(a));
}

float gnoise(vec2 p) {
    ivec2 i = ivec2(floor(p));
    vec2 f = p - floor(p);
    vec2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float a = dot(hashGrad(i), f);
    float b = dot(hashGrad(i + ivec2(1, 0)), f - vec2(1.0, 0.0));
    float c = dot(hashGrad(i + ivec2(0, 1)), f - vec2(0.0, 1.0));
    float d = dot(hashGrad(i + ivec2(1, 1)), f - vec2(1.0, 1.0));
    return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

float pnoise(vec2 p, int period) {
    ivec2 i = ivec2(floor(p));
    vec2 f = p - floor(p);
    vec2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    ivec2 i00 = (i % period + period) % period;
    ivec2 i10 = ((i + ivec2(1, 0)) % period + period) % period;
    ivec2 i01 = ((i + ivec2(0, 1)) % period + period) % period;
    ivec2 i11 = ((i + ivec2(1, 1)) % period + period) % period;
    float a = dot(hashGrad(i00), f);
    float b = dot(hashGrad(i10), f - vec2(1.0, 0.0));
    float c = dot(hashGrad(i01), f - vec2(0.0, 1.0));
    float d = dot(hashGrad(i11), f - vec2(1.0, 1.0));
    return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

float pfbm(vec2 p, int period, int oct) {
    float s = 0.0;
    float a = 0.5;
    vec2 q = p;
    int per = period;
    for (int o = 0; o < oct; o++) {
        s += a * pnoise(q, per);
        q *= 2.0;
        per *= 2;
        a *= 0.5;
    }
    return s;
}
