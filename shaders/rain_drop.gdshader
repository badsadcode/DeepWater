// One raindrop streak. The particle system aligns each particle's Y axis with its velocity;
// here we turn the unit quad into a thin streak along that axis that always faces the camera,
// and skip any part of it inside a shelter (bridge, accommodation) so it never rains indoors.
// Positions are ship-local: the 3D scene's root is the ship, which never moves.
shader_type spatial;
render_mode unshaded, cull_disabled, blend_mix, depth_draw_never, skip_vertex_transform, shadows_disabled;

uniform vec4 tint : source_color = vec4(0.75, 0.8, 0.85, 0.35);
uniform float width = 0.012;
uniform float streak_length = 0.55;
uniform vec3 shelter_min[4];
uniform vec3 shelter_max[4];
uniform int shelter_count = 0;

varying vec3 world;
varying float along;

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	vec3 axis = normalize(MODEL_MATRIX[1].xyz);
	vec3 to_cam = CAMERA_POSITION_WORLD - origin;
	vec3 side = normalize(cross(axis, to_cam));
	// Far streaks widen so they stay about a pixel wide at low resolution instead of vanishing.
	float widen = clamp(length(to_cam) / 4.0, 1.0, 6.0);
	world = origin + side * VERTEX.x * width * widen + axis * VERTEX.y * streak_length;
	along = VERTEX.y + 0.5;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	NORMAL = (VIEW_MATRIX * vec4(-to_cam, 0.0)).xyz;
}

void fragment() {
	for (int i = 0; i < shelter_count; i++) {
		if (all(greaterThan(world, shelter_min[i])) && all(lessThan(world, shelter_max[i]))) {
			discard;
		}
	}
	ALBEDO = tint.rgb;
	ALPHA = tint.a * (0.35 + 0.65 * along); // the head of the drop is brighter than its tail
}
