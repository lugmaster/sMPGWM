shader_type canvas_item;
render_mode unshaded, blend_add;

instance uniform vec3 throttle = vec3(0.0);
instance uniform float phase = 0.0;

float hash_cell(vec2 p) {
    vec3 v = fract(p.xyx * vec3(0.1031, 0.1030, 0.0973));
    v += dot(v, v.yzx + 33.33);
    return fract((v.x + v.y) * v.z);
}

float noise_field(vec2 p) {
    vec2 cell = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash_cell(cell), hash_cell(cell + vec2(1.0, 0.0)), f.x),
               mix(hash_cell(cell + vec2(0.0, 1.0)), hash_cell(cell + 1.0), f.x), f.y);
}

void fragment() {
    // Distances from the nozzle in pixels, with positive x pointing aft.
    vec2 p = vec2(112.0 - UV.x * 144.0, (UV.y - 0.5) * 80.0);
    float power = throttle.x;
    float boost = throttle.y;
    float cruise = throttle.z;
    float clock = TIME + phase;
    float flicker = 0.97 + 0.03 * sin(clock * 41.0) + 0.02 * sin(clock * 67.0);
    float reach = max(1.0, 63.0 * power * flicker);
    float x = max(0.0, p.x) / reach;
    float turbulence = noise_field(vec2(p.x * 0.066 - clock * 14.0, p.y * 0.24 + phase)) - 0.5;
    float wisps = noise_field(vec2(p.x * 0.11 - clock * 19.0, p.y * 0.57 - phase)) - 0.5;
    float t = x + (turbulence * 0.25 + wisps * 0.13) * x;
    float y = abs(p.y + x * (2.1 * sin(x * 12.0 - clock * 19.0) + 4.0 * turbulence));
    float width = max(1.0, 8.5 * (1.0 - t * t) + 1.8 * sin(5.5 * t) + turbulence * 2.3);
    float jet = smoothstep(-1.7, 0.0, p.x) * (1.0 - smoothstep(0.36, 1.03, t));
    float radius = y / width;
    float plume = jet * exp2(-1.85 * radius * radius);
    float diamonds = 0.5 + 0.5 * cos(29.0 * x + 0.6 * sin(clock * 18.0));
    float core = jet * exp2(-4.3 * radius * radius - 4.5 * x) * (1.5 + 0.6 * diamonds);
    float flare = exp2(-0.006 * p.x * p.x - 0.008 * p.y * p.y);
    float halo = exp2(-0.0039 * p.y * p.y - 6.0 * x * x - 0.009 * min(p.x, 0.0) * min(p.x, 0.0));
    vec3 outer = mix(vec3(1.0, 0.19, 0.018), vec3(0.08, 0.15, 0.95), boost);
    vec3 inner = mix(vec3(1.0, 0.75 - 0.22 * cruise, 0.085), vec3(0.12, 0.58, 1.0), boost);
    vec3 light = outer * (0.32 * halo + 1.22 * plume);
    light += inner * (flare * 0.48 + plume * (1.0 - smoothstep(0.03, 0.72, t)));
    light += mix(vec3(1.0), vec3(0.5, 0.62, 1.0), boost) * (core + 0.45 * flare);
    COLOR = vec4(COLOR.rgb * light * flicker * power, COLOR.a);
}
