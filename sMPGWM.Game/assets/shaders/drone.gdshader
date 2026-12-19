shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;

varying vec2 pixel;
varying vec3 state;

void vertex() {
    float margin = INSTANCE_CUSTOM.w;
    pixel = UV * vec2(INSTANCE_CUSTOM.x + 2.0 * margin, 2.0 * margin) - margin;
    state = INSTANCE_CUSTOM.xyz;
}

float plate(vec2 p, vec2 half_size, float bevel) {
    vec2 d = abs(p) - half_size;
    return 1.0 - smoothstep(-0.55, 0.55, max(max(d.x, d.y), (d.x + d.y + bevel) * 0.707));
}

void fragment() {
    float reach = state.x;
    float phase = state.y;
    float clock = state.z;
    vec3 tint = COLOR.rgb;
    vec2 p = pixel - vec2(reach, 0.0);
    vec3 light = vec3(0.0);
    float opacity = 0.0;

    if (reach > 0.0) {
        float fire = smoothstep(0.0, 0.08, phase) * (1.0 - smoothstep(0.66, 0.87, phase));
        float y2 = pixel.y * pixel.y;
        float gate = smoothstep(-0.8, 0.8, pixel.x) * (1.0 - smoothstep(-5.0, -3.0, p.x));
        float ripple = 0.9 + 0.1 * cos(pixel.x * 0.45 + clock * 56.0);
        float core = exp2(-1.1 * y2);
        float halo = exp2(-0.14 * y2);
        // Keep the colored center readable over sunlit planets and shields.
        opacity = min(1.0, 0.7 * core + 0.48 * halo) * fire * gate;
        light += (tint * (0.39 * halo + 0.88 * core) + vec3(0.12 * core)) * fire * gate * ripple;

        float r2 = dot(pixel, pixel);
        float flash = fire * (1.0 + 0.4 * exp2(-75.0 * (phase - 0.13) * (phase - 0.13)));
        float bloom = exp2(-0.028 * r2);
        opacity = max(opacity, min(1.0, 1.15 * bloom) * fire);
        light += (tint * (0.84 * bloom + 0.56 * exp2(-0.19 * r2))
                 + vec3(0.89 * exp2(-0.55 * r2))) * flash;
        if (r2 < 170.0) {
            float scatter = 2.0 * phase;
            vec2 ray = vec2(cos(scatter), sin(scatter)) * (2.0 + 10.0 * phase);
            for (int i = 0; i < 3; i++) {
                vec2 d = pixel - ray;
                light += (tint + 0.3) * exp2(-1.8 * dot(d, d)) * fire * (1.0 - phase);
                ray = mat2(vec2(-0.5, 0.866), vec2(-0.866, -0.5)) * ray;
            }
        }
    }

    if (abs(p.x) < 15.0) {
        // Two armoured pods, a recessed bridge and a forward-facing lens.
        p *= 0.88;
        vec2 pod = vec2(p.x - 0.55, abs(p.y) - 4.65);
        float frame = max(plate(pod, vec2(3.2, 2.1), 1.1), plate(p, vec2(5.1, 3.25), 1.5));
        float shell = max(plate(pod, vec2(2.55, 1.5), 0.9), plate(p, vec2(4.5, 2.7), 1.25));
        // Hull greys sampled from Fighter_128x128V2.png, in 8-bit levels.
        float metal = mix(45.0, 192.0, shell);
        metal = mix(metal, 76.0, plate(pod, vec2(1.7, 0.8), 0.5));
        metal = mix(metal, 105.0, plate(p, vec2(3.55, 1.9), 0.95));
        metal = mix(metal, 163.0, plate(p - vec2(1.55, 0.0), vec2(0.75, 2.0), 0.4));
        light = mix(light, vec3(metal / 255.0), frame);
        opacity = max(opacity, frame);
        vec2 lens = p + vec2(3.45, 0.0);
        float glow = dot(lens, lens);
        light += tint * (0.43 * exp2(-0.16 * glow) + exp2(-0.64 * glow)) + vec3(0.47 * exp2(-glow));
        float exhaust = max(0.0, pod.x - 2.5);
        float thrust = reach > 0.0 ? 1.0 : 0.32;
        float jet = smoothstep(1.5, 2.8, pod.x) * exp2(-thrust * 0.13 * exhaust * exhaust - pod.y * pod.y);
        light += tint * jet * (0.9 + 0.16 * sin(clock * 41.0));
    }
    COLOR = vec4(light, opacity) * COLOR.a;
}
