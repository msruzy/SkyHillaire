// Sky LUT lookup functions shared by background, env cube, clouds, and ocean shading
// Expects F (FrameData), transLUT (sampler2D), skyLUT (sampler2D) in the including shader

float camR() {
    return RG + F.atmo.y;
}

vec3 sampleTrans(float r, float mu) {
    return textureLod(transLUT, transRMuToUV(r, mu), 0.0).rgb;
}

vec3 sunIlluminance() {
    return sampleTrans(camR(), F.sunDir.y) * F.sunDir.w;
}

vec2 skyViewUV(vec3 dir) {
    float r = camR();
    float vHorizon = rhoOf(r);
    float cosBeta = vHorizon / r;
    float beta = acos(clamp(cosBeta, -1.0, 1.0));
    float zha = PI - beta;
    float vzc = clamp(dir.y, -1.0, 1.0);
    vec2 uv;
    if (vzc >= -cosBeta) {
        float coord = acos(vzc) / zha;
        coord = 1.0 - coord;
        coord = sqrt(max(coord, 0.0));
        coord = 1.0 - coord;
        uv.y = coord * 0.5;
    } else {
        float coord = (acos(vzc) - zha) / beta;
        coord = sqrt(max(coord, 0.0));
        uv.y = coord * 0.5 + 0.5;
    }
    float dl = length(dir.xz);
    float sl = length(F.sunDir.xz);
    float lvc = 1.0;
    if (dl > 1e-6 && sl > 1e-6) {
        lvc = clamp(dot(dir.xz, F.sunDir.xz) / (dl * sl), -1.0, 1.0);
    }
    uv.x = sqrt(max(-lvc * 0.5 + 0.5, 0.0));
    return vec2(fromUnitToSubUvs(uv.x, WATER_SKY_W), fromUnitToSubUvs(uv.y, WATER_SKY_H));
}

vec3 skyAtmo(vec3 dir) {
    return textureLod(skyLUT, skyViewUV(dir), 0.0).rgb * F.sunDir.w;
}
