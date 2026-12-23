shader_type canvas_item;
render_mode unshaded, blend_add;

instance uniform float phase = 0.0;
instance uniform bool mining = false;
instance uniform bool impact = false;
instance uniform vec2 cut_start;
varying vec2 point;

#include "res://assets/shaders/field_noise.gdshaderinc"
#include "res://assets/shaders/impact_ripple.gdshaderinc"

void vertex() {
    point = VERTEX;
}

vec3 cutting_light(vec2 p, vec3 tint, float power) {
    float wave = cos(TAU * (phase * 3.6 - p.x * 1.25));
    float width = 0.68 + 0.28 * power + 0.12 * wave;
    float y = p.y / width;
    float core = exp2(-1.85 * y * y);
    float halo = exp2(-0.15 * y * y);
    float sputter = 0.88 + 0.12 * sin(phase * 73.0 + p.x * 31.0);
    return (tint * (0.65 * halo + 1.2 * core) + vec3(0.85 * core)) * power * sputter;
}

vec3 contact_light(vec2 p, vec3 tint, float power) {
    float aa = clamp(0.65 * length(fwidth(p)), 0.55, 2.0);
    vec2 surface = p - cut_start;
    vec3 hits = ripple(surface, phase * 1.1, 23.0, aa);
    if (phase > 0.32) hits += ripple(p, (phase - 0.32) * 1.55, 17.0, aa);
    float plasma = field_noise(surface * 0.22 + vec2(phase * 2.0, -phase));
    float cells = hex_grid(surface, aa);
    vec3 light = tint * (0.14 * cells * hits.x + (0.28 + 0.4 * plasma) * hits.y)
               + (tint + 0.25) * hits.z;

    // Keep a hot seam behind the cutting point as it travels across the rock.
    float along = clamp(dot(p, cut_start) / max(dot(cut_start, cut_start), 0.001), 0.0, 1.0);
    vec2 offset = p - cut_start * along;
    float seam = exp2(-0.23 * dot(offset, offset)) * (1.0 - 0.7 * along);
    float d2 = dot(p, p);
    float flare = exp2(-0.038 * d2) * (0.55 + plasma);
    light += tint * (seam + flare * power) + vec3(1.7 * exp2(-0.33 * d2) * power);
    return light * (1.0 - smoothstep(19.0, 27.0, length(p)));
}

void fragment() {
    vec3 tint = COLOR.rgb;
    if (mining || impact) {
        float envelope = smoothstep(0.0, 0.045, phase) * (1.0 - smoothstep(0.72, 0.91, phase));
        float power = 0.62 + 0.38 * cos(TAU * (3.6 * phase - 0.23));
        vec3 light = impact ? contact_light(point, tint, power) : cutting_light(point, tint, power);
        COLOR = vec4(light, envelope * COLOR.a);
    } else {
        float y = point.y / 6.0;
        float glow = exp(-y * y * 6.0);
        float core = exp(-y * y * 180.0);
        float envelope = smoothstep(0.0, 0.06, phase) * (1.0 - smoothstep(0.5, 1.0, phase));
        float ends = smoothstep(0.0, 0.02, point.x) * smoothstep(0.0, 0.02, 1.0 - point.x);
        COLOR = vec4(tint * glow + vec3(core), (glow * 0.6 + core * 0.4) * envelope * ends * COLOR.a);
    }
}
