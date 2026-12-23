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
