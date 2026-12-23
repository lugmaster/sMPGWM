shader_type canvas_item;
render_mode unshaded, blend_add;

instance uniform bool blocking = false;
instance uniform float activation = 1.0;
instance uniform vec4 ripples = vec4(1.0);
instance uniform vec2 hit_a;
instance uniform vec2 hit_b;
instance uniform vec2 hit_c;
instance uniform vec2 hit_d;

#include "res://assets/shaders/field_noise.gdshaderinc"
#include "res://assets/shaders/impact_ripple.gdshaderinc"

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
