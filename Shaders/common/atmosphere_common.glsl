// Common Hillaire 2020 / Bruneton Atmospheric Scattering & Sky Grade GLSL helpers
// Ported from pmndrs/sky/src/core/wgsl/atmosphere.wgsl.ts and backends/tsl/grade.tsl.ts

const float PI = 3.1415926535897932;
const float PLANET_RADIUS_OFFSET = 0.01;
const int GRADE_AZIMUTH_RES = 32;
const int GRADE_ELEVATION_RES = 64;

// std140-aligned Sky & Atmosphere UBO shared across LUTs, Sky, Stars, Haze, and Fog
struct AtmosphereData
{
    vec4 rayleighScattering_rayleighExpScale; // xyz = rayleighScattering, w = rayleighDensityExpScale
    vec4 mieScattering_miePhaseG;             // xyz = mieScattering, w = miePhaseG
    vec4 mieExtinction_mieExpScale;           // xyz = mieExtinction, w = mieDensityExpScale
    vec4 mieAbsorption_bottomRadius;          // xyz = mieAbsorption, w = bottomRadius
    vec4 absorptionExtinction_topRadius;      // xyz = absorptionExtinction, w = topRadius
    vec4 groundAlbedo_multiScatterFactor;     // xyz = groundAlbedo, w = multiScatteringFactor
    vec4 absorptionTent;                      // x = layerWidth, y = const0, z = linear0, w = const1
    vec4 absorptionTentExtra;                 // x = linear1, y = luminanceScale, z = viewHeightKm, w = mirrorBelowHorizon

    vec4 sunDirection_sunDiscCos;             // xyz = sunDir, w = cos(halfAngle)
    vec4 sunColor_sunDiscCosInner;            // xyz = sunColor, w = cos(halfAngle * (1 - softness))
    vec4 sunDiscParams;                       // x = showSunDisc, y = sunDiscIntensity, z = sunDiscOnSky, w = gradeEnabled
    vec4 upVector_gradeW;                     // xyz = upVector, w = gradeW

    vec4 skyLuminanceFactor_milkyWayIntensity;// xyz = skyLuminanceFactor, w = milkyWayIntensity
    vec4 moonDirection_moonDiscCos;           // xyz = moonDir, w = cos(moonHalfAngle)
    vec4 moonColor_moonIntensity;             // xyz = moonColor, w = moonIntensity
    vec4 moonFlags;                           // x = showMoonDisc, y = moonDiscOnSky, z = moonPhase, w = moonPhaseShading
    vec4 nightParams;                         // x = moonDaylightFade, y = milkyWayContrast, z = cameraAltitudeM, w = timeSeconds

    mat4 gradeMatrix;                         // upper 3x3 used
    mat4 milkyWayMatrix;                      // upper 3x3 world -> galactic
};

float fromUnitToSubUvs(float u, float resolution)
{
    return (u + 0.5 / resolution) * (resolution / (resolution + 1.0));
}

float fromSubUvsToUnit(float u, float resolution)
{
    return (u - 0.5 / resolution) * (resolution / (resolution - 1.0));
}

float rayleighPhase(float cosTheta)
{
    return (3.0 / (16.0 * PI)) * (1.0 + cosTheta * cosTheta);
}

float hgPhase(float cosTheta, float g)
{
    float g2 = g * g;
    float numer = 1.0 - g2;
    float denom = 1.0 + g2 + 2.0 * g * cosTheta;
    return numer / (4.0 * PI * denom * sqrt(max(denom, 1e-12)));
}

float raySphereIntersectNearest(vec3 ro, vec3 rd, vec3 center, float radius)
{
    float a = dot(rd, rd);
    vec3 s0r0 = ro - center;
    float b = 2.0 * dot(rd, s0r0);
    float c = dot(s0r0, s0r0) - radius * radius;
    float delta = b * b - 4.0 * a * c;
    if (delta < 0.0) return -1.0;

    float sqrtDelta = sqrt(max(delta, 0.0));
    float denomInv = 1.0 / max(2.0 * a, 1e-20);
    float sol0 = (-b - sqrtDelta) * denomInv;
    float sol1 = (-b + sqrtDelta) * denomInv;
    if (sol0 < 0.0 && sol1 < 0.0) return -1.0;
    if (sol0 < 0.0) return max(0.0, sol1);
    if (sol1 < 0.0) return max(0.0, sol0);
    return max(0.0, min(sol0, sol1));
}

vec3 getSphericalDir(float thetaIndex, float phiIndex, float sqrtN)
{
    float cosPhi = 1.0 - (2.0 * phiIndex) / sqrtN;
    float sinPhi = sqrt(max(0.0, 1.0 - cosPhi * cosPhi));
    float theta = (2.0 * PI * thetaIndex) / sqrtN;
    return vec3(sinPhi * cos(theta), sinPhi * sin(theta), cosPhi);
}

vec2 uvToTransmittanceLutParams(vec2 uv, float bottomRadius, float topRadius)
{
    float xMu = uv.x;
    float xR = uv.y;
    float topR2 = topRadius * topRadius;
    float botR2 = bottomRadius * bottomRadius;
    float H = sqrt(max(0.0, topR2 - botR2));
    float rho = H * xR;
    float viewHeight = sqrt(rho * rho + botR2);
    float dMin = topRadius - viewHeight;
    float dMax = rho + H;
    float d = dMin + xMu * (dMax - dMin);
    float vzca = 1.0;
    if (d > 0.0)
    {
        vzca = (H * H - rho * rho - d * d) / max(2.0 * viewHeight * d, 1e-20);
    }
    return vec2(viewHeight, clamp(vzca, -1.0, 1.0));
}

vec2 transmittanceLutParamsToUv(float viewHeight, float viewZenithCosAngle, float bottomRadius, float topRadius)
{
    float topR2 = topRadius * topRadius;
    float botR2 = bottomRadius * bottomRadius;
    float H = sqrt(max(0.0, topR2 - botR2));
    float rho = sqrt(max(0.0, viewHeight * viewHeight - botR2));
    float disc = viewHeight * viewHeight * (viewZenithCosAngle * viewZenithCosAngle - 1.0) + topR2;
    float d = max(0.0, -viewHeight * viewZenithCosAngle + sqrt(max(disc, 0.0)));
    float dMin = topRadius - viewHeight;
    float dMax = rho + H;
    float xMu = (d - dMin) / max(dMax - dMin, 1e-20);
    float xR = rho / max(H, 1e-20);
    return vec2(xMu, xR);
}

vec2 skyViewLutParamsToUv(
    bool intersectsGround,
    float viewZenithCosAngle,
    float lightViewCosAngle,
    float viewHeight,
    float bottomRadius,
    vec2 lutSize)
{
    float botR2 = bottomRadius * bottomRadius;
    float vh2 = viewHeight * viewHeight;
    float vHorizon = sqrt(max(vh2 - botR2, 0.0));
    float cosBeta = vHorizon / max(viewHeight, 1e-6);
    float beta = acos(clamp(cosBeta, -1.0, 1.0));
    float zenithHorizonAngle = PI - beta;
    float vzAcos = acos(clamp(viewZenithCosAngle, -1.0, 1.0));

    float uvY;
    if (!intersectsGround)
    {
        float cs0 = vzAcos / max(zenithHorizonAngle, 1e-6);
        float cs1 = 1.0 - cs0;
        float cs2 = sqrt(max(cs1, 0.0));
        uvY = (1.0 - cs2) * 0.5;
    }
    else
    {
        float cg0 = (vzAcos - zenithHorizonAngle) / max(beta, 1e-6);
        float cg1 = sqrt(max(cg0, 0.0));
        uvY = cg1 * 0.5 + 0.5;
    }

    float uvXraw = sqrt(clamp(-lightViewCosAngle * 0.5 + 0.5, 0.0, 1.0));
    return vec2(fromUnitToSubUvs(uvXraw, lutSize.x), fromUnitToSubUvs(uvY, lutSize.y));
}

vec2 multiScatterLutParamsToUv(float sunZenithCos, float altitude01, vec2 lutSize)
{
    float u = sunZenithCos * 0.5 + 0.5;
    return vec2(
        (u + 0.5 / lutSize.x) * (lutSize.x / (lutSize.x + 1.0)),
        (altitude01 + 0.5 / lutSize.y) * (lutSize.y / (lutSize.y + 1.0))
    );
}

float computeLightViewCosAngle(vec3 viewDir, vec3 upVec, vec3 sunDir)
{
    vec3 horizView = viewDir - upVec * dot(viewDir, upVec);
    vec3 horizSun = sunDir - upVec * dot(sunDir, upVec);
    float vLen = length(horizView);
    float sLen = length(horizSun);
    if (vLen < 1e-5 || sLen < 1e-5) return 1.0;
    return clamp(dot(horizView / vLen, horizSun / sLen), -1.0, 1.0);
}

bool moveToTopAtmosphere(inout vec3 worldPos, vec3 worldDir, float topRadius)
{
    float viewHeight = length(worldPos);
    if (viewHeight > topRadius)
    {
        float tTop = raySphereIntersectNearest(worldPos, worldDir, vec3(0.0), topRadius);
        if (tTop < 0.0)
            return false;
        vec3 up0 = worldPos / max(viewHeight, 1e-6);
        worldPos = worldPos + worldDir * tTop - up0 * PLANET_RADIUS_OFFSET;
    }
    return true;
}

void sampleMedium(
    float altitude,
    AtmosphereData atmo,
    out vec3 scattering,
    out vec3 extinction)
{
    float densityMie = exp(atmo.mieExtinction_mieExpScale.w * altitude);
    float densityRay = exp(atmo.rayleighScattering_rayleighExpScale.w * altitude);

    float ozo0 = atmo.absorptionTent.z * altitude + atmo.absorptionTent.y;
    float ozo1 = atmo.absorptionTentExtra.x * altitude + atmo.absorptionTent.w;
    float densityOzo = clamp(altitude < atmo.absorptionTent.x ? ozo0 : ozo1, 0.0, 1.0);

    vec3 mieScat = atmo.mieScattering_miePhaseG.xyz * densityMie;
    vec3 rayScat = atmo.rayleighScattering_rayleighExpScale.xyz * densityRay;
    vec3 mieExt = atmo.mieExtinction_mieExpScale.xyz * densityMie;
    vec3 ozoExt = atmo.absorptionExtinction_topRadius.xyz * densityOzo;

    scattering = mieScat + rayScat;
    extinction = mieExt + rayScat + ozoExt;
}

struct RaymarchResult
{
    vec3 L;
    vec3 transmittance;
};

RaymarchResult integrateScatteredLuminance(
    vec3 worldPos,
    vec3 worldDir,
    vec3 sunDir,
    AtmosphereData atmo,
    sampler2D transmittanceLut,
    sampler2D multiScatterLut,
    float sampleCount,
    bool ground,
    bool mieRayPhase,
    float tMaxOverride,
    float sampleJitter,
    bool uniformSegments)
{
    float bottomRadius = atmo.mieAbsorption_bottomRadius.w;
    float topRadius = atmo.absorptionExtinction_topRadius.w;
    vec2 msSize = vec2(textureSize(multiScatterLut, 0));

    float tBottom = raySphereIntersectNearest(worldPos, worldDir, vec3(0.0), bottomRadius);
    float tTop = raySphereIntersectNearest(worldPos, worldDir, vec3(0.0), topRadius);

    float tMax = 0.0;
    if (tBottom < 0.0)
    {
        tMax = (tTop < 0.0) ? 0.0 : tTop;
    }
    else
    {
        tMax = (tTop > 0.0) ? min(tTop, tBottom) : tBottom;
    }

    if (tMaxOverride >= 0.0)
    {
        tMax = min(tMax, tMaxOverride);
    }

    float cosTheta = dot(sunDir, worldDir);
    float miePhaseValue = mieRayPhase ? hgPhase(-cosTheta, atmo.mieScattering_miePhaseG.w) : (1.0 / (4.0 * PI));
    float rayleighPhaseValue = mieRayPhase ? rayleighPhase(cosTheta) : (1.0 / (4.0 * PI));

    vec3 L = vec3(0.0);
    vec3 throughput = vec3(1.0);
    float tPrev = 0.0;
    float atmThickness = max(topRadius - bottomRadius, 1e-6);

    for (float s = 0.0; s < sampleCount; s += 1.0)
    {
        float newT;
        float dt;
        if (uniformSegments)
        {
            float t0 = (s / sampleCount) * tMax;
            float t1 = ((s + 1.0) / sampleCount) * tMax;
            dt = t1 - t0;
            newT = mix(t0, t1, sampleJitter);
        }
        else
        {
            float f0 = s / sampleCount;
            float f1 = (s + 1.0) / sampleCount;
            f0 *= f0;
            f1 *= f1;
            float t0 = tMax * f0;
            float t1 = tMax * f1;
            dt = t1 - t0;
            newT = mix(t0, t1, sampleJitter);
        }
        tPrev = newT;

        vec3 P = worldPos + worldDir * newT;
        float pHeight = length(P);
        float altitude = pHeight - bottomRadius;
        vec3 up = P / max(pHeight, 1e-6);

        float densityMie = exp(atmo.mieExtinction_mieExpScale.w * altitude);
        float densityRay = exp(atmo.rayleighScattering_rayleighExpScale.w * altitude);
        float ozo0 = atmo.absorptionTent.z * altitude + atmo.absorptionTent.y;
        float ozo1 = atmo.absorptionTentExtra.x * altitude + atmo.absorptionTent.w;
        float densityOzo = clamp(altitude < atmo.absorptionTent.x ? ozo0 : ozo1, 0.0, 1.0);

        vec3 mieScat = atmo.mieScattering_miePhaseG.xyz * densityMie;
        vec3 rayScat = atmo.rayleighScattering_rayleighExpScale.xyz * densityRay;
        vec3 scattering = mieScat + rayScat;
        vec3 extinction = atmo.mieExtinction_mieExpScale.xyz * densityMie + rayScat + atmo.absorptionExtinction_topRadius.xyz * densityOzo;

        vec3 extSafe = max(extinction, vec3(1e-6));
        vec3 sampleTransmittance = exp(-extinction * dt);

        float sunZenithCos = dot(sunDir, up);
        vec2 tUv = transmittanceLutParamsToUv(pHeight, sunZenithCos, bottomRadius, topRadius);
        vec3 transmittanceToSun = textureLod(transmittanceLut, tUv, 0.0).rgb;

        vec3 phaseTimesScattering = mieRayPhase
            ? (mieScat * miePhaseValue + rayScat * rayleighPhaseValue)
            : (scattering * (1.0 / (4.0 * PI)));

        float tEarth = raySphereIntersectNearest(P + up * PLANET_RADIUS_OFFSET, sunDir, vec3(0.0), bottomRadius);
        float earthShadow = (tEarth >= 0.0) ? 0.0 : 1.0;
        vec3 directInScatter = earthShadow * transmittanceToSun * phaseTimesScattering;

        float altitude01 = clamp(altitude / atmThickness, 0.0, 1.0);
        vec2 msUv = multiScatterLutParamsToUv(sunZenithCos, altitude01, msSize);
        vec3 multiScatteredLum = textureLod(multiScatterLut, msUv, 0.0).rgb;

        vec3 S = directInScatter + multiScatteredLum * scattering * atmo.groundAlbedo_multiScatterFactor.w;
        vec3 Sint = (S - S * sampleTransmittance) / extSafe;
        L += throughput * Sint;
        throughput *= sampleTransmittance;
    }

    if (ground && tBottom > 0.0 && tMax == tBottom)
    {
        vec3 Pg = worldPos + worldDir * tBottom;
        float pHeightG = length(Pg);
        vec3 upG = Pg / max(pHeightG, 1e-6);
        float sunZenithCosG = dot(sunDir, upG);
        vec2 tUvG = transmittanceLutParamsToUv(pHeightG, sunZenithCosG, bottomRadius, topRadius);
        vec3 transmittanceToSunG = textureLod(transmittanceLut, tUvG, 0.0).rgb;
        float NdotL = clamp(dot(upG, normalize(sunDir)), 0.0, 1.0);
        L += transmittanceToSunG * throughput * NdotL * atmo.groundAlbedo_multiScatterFactor.xyz / PI;
    }

    RaymarchResult res;
    res.L = L;
    res.transmittance = throughput;
    return res;
}

vec3 applySkyGrade(
    vec3 color,
    float viewZenithCosAngle,
    float lightViewCosAngle,
    AtmosphereData atmo,
    sampler3D colorizeTex,
    sampler3D fillGainTex,
    float fillWeight)
{
    float e = asin(clamp(viewZenithCosAngle, -1.0, 1.0)) * (2.0 / PI);
    float s = sign(e) * sqrt(abs(e));
    float x = (s + 1.0) * 0.5;
    float v = (x * float(GRADE_ELEVATION_RES - 1) + 0.5) / float(GRADE_ELEVATION_RES);

    float az = acos(clamp(lightViewCosAngle, -1.0, 1.0)) * (1.0 / PI);
    float u = (az * float(GRADE_AZIMUTH_RES - 1) + 0.5) / float(GRADE_AZIMUTH_RES);

    vec3 uvw = vec3(u, v, atmo.upVector_gradeW.w);
    vec4 colorize = textureLod(colorizeTex, uvw, 0.0);
    vec4 fillGain = textureLod(fillGainTex, uvw, 0.0);

    vec3 c1 = max(mat3(atmo.gradeMatrix) * color, vec3(0.0));
    float avg = dot(c1, vec3(1.0 / 3.0));
    vec3 c2 = c1 * (1.0 - colorize.a) + colorize.rgb * avg;

    float displayScale = 1.0 / max(atmo.absorptionTentExtra.y, 1e-4);
    return c2 * fillGain.a + fillGain.rgb * displayScale * fillWeight;
}

float luminanceRec709(vec3 c)
{
    return dot(c, vec3(0.2126, 0.7152, 0.0722));
}

vec2 equirectUV(vec3 dir)
{
    vec3 d = normalize(dir);
    float u = atan(d.z, d.x) / (2.0 * PI) + 0.5;
    float v = asin(clamp(d.y, -1.0, 1.0)) / PI + 0.5;
    return vec2(u, v);
}
