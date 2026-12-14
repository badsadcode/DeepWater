// Deep Water ocean surface: Gerstner waves driven by the same WaveField the ship's motion uses.
//
// The mesh stays centred under the ship (the ship is the origin, see docs/ARCHITECTURE.md).
// Each wave's phase AT THE SHIP is computed on the CPU in double precision and passed in, so
// the shader only ever works with small local coordinates: no float jitter mid-Atlantic.
shader_type spatial;
render_mode blend_mix, cull_back, depth_draw_opaque, diffuse_burley, specular_schlick_ggx;

const int MAX_WAVES = 12;

uniform int wave_count = 0;
uniform vec4 waves[MAX_WAVES];       // x: direction east, y: direction north, z: wavenumber k, w: amplitude
uniform vec4 wave_extra[MAX_WAVES];  // x: phase at the ship (rad), y: Gerstner steepness Q

uniform float fade_start = 1400.0;   // waves fade to flat towards the edge of the detailed patch
uniform float fade_end = 1900.0;
uniform float hole_radius = 0.0;     // far plane only: don't draw under the detailed patch

uniform float whitecaps = 0.0;       // 0 below force 4 … 1 in a gale: breaking crests all over
uniform float rain = 0.0;            // rain roughens the surface and dulls reflections
uniform vec2 sea_offset = vec2(0.0); // ship position (east, north) mod 4096 m, so whitecaps stay on the water
uniform vec3 deep_color : source_color = vec3(0.012, 0.055, 0.085);
uniform vec3 crest_color : source_color = vec3(0.04, 0.16, 0.19);
uniform vec3 foam_color : source_color = vec3(0.85, 0.9, 0.92);

varying float v_height;
varying float v_foam;
varying vec2 v_local;

float hash3(vec3 p) {
	p = fract(p * 0.3183099 + vec3(0.1, 0.2, 0.3));
	p *= 17.0;
	return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
}

// Smooth 3D value noise: whitecaps appear, live a few seconds and fade.
float noise3(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = mix(mix(hash3(i), hash3(i + vec3(1, 0, 0)), f.x), mix(hash3(i + vec3(0, 1, 0)), hash3(i + vec3(1, 1, 0)), f.x), f.y);
	float b = mix(mix(hash3(i + vec3(0, 0, 1)), hash3(i + vec3(1, 0, 1)), f.x), mix(hash3(i + vec3(0, 1, 1)), hash3(i + vec3(1, 1, 1)), f.x), f.y);
	return mix(a, b, f.z);
}

void vertex() {
	v_local = VERTEX.xz;
	vec2 p = vec2(VERTEX.x, -VERTEX.z);            // sea frame: (east, north)
	float fade = 1.0 - smoothstep(fade_start, fade_end, length(p));

	vec3 disp = vec3(0.0);                          // (east, up, north)
	vec3 dPdx = vec3(1.0, 0.0, 0.0);                // ∂P/∂east
	vec3 dPdy = vec3(0.0, 0.0, 1.0);                // ∂P/∂north
	for (int i = 0; i < wave_count; i++) {
		vec2 D = waves[i].xy;
		float k = waves[i].z;
		float A = waves[i].w * fade;
		float Q = wave_extra[i].y;
		float ph = k * dot(D, p) + wave_extra[i].x;
		float c = cos(ph);
		float s = sin(ph);
		disp += vec3(-Q * A * D.x * s, A * c, -Q * A * D.y * s);
		float qakc = Q * A * k * c;
		float aks = A * k * s;
		dPdx += vec3(-qakc * D.x * D.x, -aks * D.x, -qakc * D.x * D.y);
		dPdy += vec3(-qakc * D.x * D.y, -aks * D.y, -qakc * D.y * D.y);
	}
	VERTEX += vec3(disp.x, disp.y, -disp.z);
	vec3 n = normalize(cross(dPdy, dPdx));          // sea frame, up = +y
	NORMAL = vec3(n.x, n.y, -n.z);
	v_height = disp.y;
	// Where the surface folds (Jacobian → 0) the crest breaks: foam.
	float jacobian = dPdx.x * dPdy.z - dPdx.z * dPdy.x;
	v_foam = 1.0 - smoothstep(0.35, 0.75, jacobian);
}

void fragment() {
	if (hole_radius > 0.0 && length(v_local) < hole_radius) {
		discard;
	}
	float crest = clamp(v_height * 0.35 + 0.5, 0.0, 1.0);
	vec3 water = mix(deep_color, crest_color, crest * crest);
	// Whitecaps: patches of broken water on the crests, more of them as the wind rises.
	vec2 sea = vec2(v_local.x, -v_local.y) + sea_offset;
	float caps = noise3(vec3(sea / 7.0, TIME * 0.35)) * noise3(vec3(sea / 23.0, TIME * 0.1 + 5.0));
	float on_crest = smoothstep(0.45, 0.85, crest);
	// caps is a product of two noises (mean ~0.25): above ~0.4 is roughly the top tenth.
	float whitecap = whitecaps * on_crest * smoothstep(0.56 - whitecaps * 0.14, 0.62 - whitecaps * 0.14, caps);
	float foam = max(v_foam, whitecap);
	ALBEDO = mix(water, foam_color, foam * 0.8);
	// Distant waves are smaller than a pixel: widen the highlight instead of letting it sparkle.
	float dist = length(VERTEX);
	ROUGHNESS = max(max(mix(0.04, 0.6, foam), mix(0.04, 0.3, smoothstep(150.0, 2500.0, dist))), rain * 0.22);
	METALLIC = 0.0;
	SPECULAR = 0.6;
}
