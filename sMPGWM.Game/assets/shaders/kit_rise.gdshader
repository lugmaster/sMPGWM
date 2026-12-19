shader_type particles;
render_mode disable_velocity;

float sample_seed(inout uint seed) {
    seed = seed * 747796405u + 2891336453u;
    uint bits = ((seed >> ((seed >> 28u) + 4u)) ^ seed) * 277803737u;
    return float((bits >> 22u) ^ bits) / 4294967296.0;
}

void start() {
    uint seed = RANDOM_SEED + INDEX * 2654435761u;
    CUSTOM.x = sample_seed(seed) * 2.0 - 1.0;
    CUSTOM.y = 0.0;
    CUSTOM.z = sample_seed(seed);
    CUSTOM.w = sample_seed(seed);
    float size = mix(0.38, 1.05, sample_seed(seed));
    TRANSFORM[0].x = size;
    TRANSFORM[1].y = size * mix(0.72, 1.35, CUSTOM.w);
}

void process() {
    CUSTOM.y += DELTA / LIFETIME;
    float age = CUSTOM.y;
    float phase = CUSTOM.z * TAU;
    float x = CUSTOM.x * (51.0 - 12.0 * age) + 4.0 * sin(phase + age * 5.0);
    float y = 8.0 + 34.0 * CUSTOM.z - mix(102.0, 157.0, CUSTOM.w) * age;
    TRANSFORM[3].xy = vec2(x, y);
    float fade = smoothstep(0.0, 0.12, age) * (1.0 - smoothstep(0.58, 1.0, age));
    COLOR = vec4(vec3(1.0), fade * (0.87 + 0.13 * cos(phase + age * 15.0)));
    if (age >= 1.0) {
        ACTIVE = false;
    }
}
