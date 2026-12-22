shader_type canvas_item;
render_mode unshaded, blend_add;

instance uniform bool blocking = false;
instance uniform float activation = 1.0;
instance uniform vec4 ripples = vec4(1.0);
instance uniform vec2 hit_a;
instance uniform vec2 hit_b;
instance uniform vec2 hit_c;
instance uniform vec2 hit_d;

float hash_cell(vec2 p) {
    vec3 v = fract(p.xyx * vec3(0.1031, 0.1030, 0.0973));
    v += dot(v, v.yzx + 33.33);
    return fract((v.x + v.y) * v.z);
}

float field_noise(vec2 p) {
    vec2 cell = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash_cell(cell), hash_cell(cell + vec2(1.0, 0.0)), f.x),
               mix(hash_cell(cell + vec2(0.0, 1.0)), hash_cell(cell + 1.0), f.x), f.y);
}

float hex_grid(vec2 p, float aa) {
    vec2 pitch = vec2(8.0, 13.8564);
    vec2 a = abs(mod(p, pitch) - pitch * 0.5);
    vec2 b = abs(mod(p + pitch * 0.5, pitch) - pitch * 0.5);
    vec2 q = dot(a, a) < dot(b, b) ? a : b;
    float edge = max(q.x, dot(q, vec2(0.5, 0.8660254)));
    return smoothstep(4.0 - aa, 4.0, edge);
}

// Each hit reveals the field, then sends a sharp front and a softer echo across it.
vec3 ripple(vec2 p, float age, float reach, float aa) {
    if (age >= 1.0) return vec3(0.0);
    float d = length(p);
    float radius = reach * age * (1.45 - 0.45 * age);
    float front = d - radius;
    float fade = 1.0 - smoothstep(0.16, 1.0, age);
    float crest = 1.0 - smoothstep(0.1, 0.65 + aa, abs(front));
    float wake = exp2(-0.085 * front * front);
    float echo = 1.0 - smoothstep(0.0, 1.0 + aa, abs(front + 6.0));
    float flash = exp2(-0.028 * d * d - 15.0 * age);
    return vec3(0.55 + 0.45 * exp2(-d * 0.045), wake + 0.4 * echo, crest + flash) * fade;
}

void fragment() {
    // The mask encodes signed distance to the merged outline, positive inside.
    float depth = (texture(TEXTURE, UV).r - 0.5) * 32.0;
    vec2 size = 1.0 / TEXTURE_PIXEL_SIZE;
    vec2 p = (UV - 0.5) * size;
    float aa = clamp(0.65 * length(fwidth(p)), 0.55, 2.0);
    if (depth < -7.0) discard;
    float inside = smoothstep(-aa, aa, depth);
    float rim = 1.0 - smoothstep(0.15, 0.75 + aa, abs(depth - 0.45));
    float halo = exp2(-abs(depth) * 0.57) * smoothstep(-7.0, -3.0, depth);
    float inner = inside * exp2(-abs(depth) * 0.24);

    float phase = fract(atan(p.y, p.x + 0.0001) / TAU + 0.25);
    float turn = min(activation / 0.58, 1.0);
    float distance_behind = turn - phase;
    float reveal = smoothstep(-0.04, 0.0, distance_behind);
    float sweep = fract(distance_behind + 0.5) - 0.5;
    float pulse = smoothstep(0.0, 0.05, activation) * (1.0 - smoothstep(0.62, 1.0, activation));
    float spark = exp2(-abs(sweep) * (sweep < 0.0 ? 65.0 : 14.0))
                * (1.0 - smoothstep(0.56, 0.67, activation)) * pulse;
    float online = pulse * (0.12 + 0.4 * turn + 0.48 * reveal);

    if (blocking) online = max(online, 0.62 * turn);

    float reach = max(size.x, size.y) * 0.78;
    vec3 hits = ripple(p - hit_a, ripples.x, reach, aa)
              + ripple(p - hit_b, ripples.y, reach, aa)
              + ripple(p - hit_c, ripples.z, reach, aa)
              + ripple(p - hit_d, ripples.w, reach, aa);
    float power = min(1.0, online + hits.x);
    vec2 drift = vec2(TIME * 0.65, -TIME * 0.38);
    float clouds = field_noise(p * 0.13 + drift);
    float filaments = field_noise(p * 0.28 - drift + clouds);
    float cells = hex_grid(p, aa);
    vec3 plasma = mix(vec3(0.065, 0.012, 0.22), vec3(0.008, 0.13, 0.34), clouds);
    plasma *= 0.45 + 0.85 * filaments;
    plasma += vec3(0.01, 0.12, 0.18) * cells * (0.35 + min(hits.x, 1.0));

    vec3 light = plasma * inside * power;
    light += vec3(0.02, 0.23, 0.65) * inner * (0.4 + clouds) * power;
    light += vec3(0.08, 0.42, 0.8) * halo * power;
    light += vec3(0.18, 0.72, 0.93) * rim * (0.6 + 0.5 * filaments) * power;
    light += vec3(0.82, 1.6, 1.9) * (rim + halo + inner) * spark;
    light += inside * (vec3(0.02, 0.4, 0.76) * hits.y * (0.55 + clouds)
                     + vec3(0.65, 0.98, 1.0) * hits.z);
    COLOR = vec4(light, COLOR.a);
}
