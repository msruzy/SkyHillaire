// Shared FFT ocean simulation constants, Sim UBO layout, and complex helpers
// Requires water_common.glsl included before it

const uint SIM_N = 256u;
const uint SIM_LOGN = 8u;
const float GRAV = 9.81;
const float SURF = 7.4e-5; // surface tension / density

struct SimData {
    vec4 L[2];          // patch size per cascade ([c>>2][c&3])
    vec4 kMin[2];
    vec4 kMax[2];
    vec4 foamDecay[2];  // 1/s per cascade
    vec4 foamThresh[2]; // Jacobian threshold per cascade
    vec4 wind;          // U10 m/s, direction rad, fetch m, gamma
    vec4 swell;         // Hs m, direction rad, peak omega, spreading exponent
    vec4 misc;          // choppiness, short wave cut (m), loop period s, seed
    vec4 timeP;         // time (looped), dt, foam gain, spectrum gain
};

vec2 waveVec(uint x, uint y, float L) {
    int nx = (x >= SIM_N / 2u) ? (int(x) - int(SIM_N)) : int(x);
    int ny = (y >= SIM_N / 2u) ? (int(y) - int(SIM_N)) : int(y);
    return vec2(float(nx), float(ny)) * (2.0 * PI / L);
}

float omegaOf(float k) {
    return sqrt(GRAV * k + SURF * k * k * k);
}

float dOmegaOf(float k) {
    return (GRAV + 3.0 * SURF * k * k) / (2.0 * omegaOf(k));
}

vec2 cmul(vec2 a, vec2 b) {
    return vec2(a.x * b.x - a.y * b.y, a.x * b.y + a.y * b.x);
}

vec2 mulI(vec2 a) {
    return vec2(-a.y, a.x);
}
