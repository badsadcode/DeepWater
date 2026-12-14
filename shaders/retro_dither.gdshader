// Final pass for the "modernized PS1" look. The 3D world is rendered at low resolution with modern
// lighting; here each low-res pixel is quantised to 15-bit colour (32 levels per channel, like the
// original hardware's framebuffer) with an ordered 4x4 Bayer dither, then scaled up with nearest filtering.
shader_type canvas_item;

uniform bool enabled = true;
uniform float levels = 32.0;
uniform float dither_strength = 1.0;

const float bayer[16] = float[16](
     0.0,  8.0,  2.0, 10.0,
    12.0,  4.0, 14.0,  6.0,
     3.0, 11.0,  1.0,  9.0,
    15.0,  7.0, 13.0,  5.0);

void fragment() {
    vec4 c = texture(TEXTURE, UV);
    if (enabled) {
        ivec2 p = ivec2(UV * vec2(textureSize(TEXTURE, 0))) % 4;
        float threshold = bayer[p.y * 4 + p.x] / 16.0 - 0.5;
        vec3 q = c.rgb * (levels - 1.0) + threshold * dither_strength;
        c.rgb = clamp(floor(q + 0.5) / (levels - 1.0), 0.0, 1.0);
    }
    COLOR = vec4(c.rgb, 1.0);
}
