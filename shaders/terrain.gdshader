// Draws the one-pixel-per-tile map texture as crisp tiles.
// Adds per-tile shade variation, dotted ore patterns and an optional grid.
shader_type canvas_item;

uniform float grid_alpha = 0.0;

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

void fragment() {
	vec2 size = vec2(textureSize(TEXTURE, 0));
	vec2 t = UV * size;
	vec2 cell = floor(t);
	vec2 f = fract(t);
	vec4 c = texelFetch(TEXTURE, ivec2(cell), 0);
	vec3 col = c.rgb * (0.92 + 0.08 * hash(cell));

	if (c.a < 0.99) {
		// Ore tile: dark ground with bright nuggets.
		vec2 sub = floor(f * 3.0);
		float h = hash(cell * 3.0 + sub);
		vec2 sf = fract(f * 3.0) - 0.5 + (vec2(hash(cell + sub), hash(sub - cell)) - 0.5) * 0.3;
		float nugget = step(length(sf), 0.30) * step(0.35, h);
		col = mix(c.rgb * 0.40, c.rgb, nugget);
	}

	float g = max(step(f.x, 0.06), step(f.y, 0.06));
	col = mix(col, col * 0.72, g * grid_alpha);
	COLOR = vec4(col, 1.0);
}
