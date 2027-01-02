// Lights stopped by walls, shared by the world shader (classic lights) and the particle shader
// (effect lights). The world pass writes each pixel's world position, relative to
// GridCentre, into a second target (WorldInfoSampler when lights are drawn). The wall grid holds
// GridSize tiles a side centred on GridCentre: per tile, light through its east edge, south edge
// and whole tile (EdgeLightSampler) and the z each spans, plus 128, over 255 (EdgeHeightSampler:
// east from and to, south from and to; CentreHeightSampler: the tile's from and to).
//
// Positions are in tiles with tile centres on whole numbers; tile k covers k - 0.5 .. k + 0.5.

float2 GridCentre;
float GridSize;

// Share of light that still arrives where trees, furniture or windows dim it (light bouncing
// around), 0..1. Solid walls stop it all: light inside does not glow on the walls outside.
float ShadowFill;

// How wide a light is, in tiles: its shadows soften by the share of it a wall's end hides. 0 is a
// point light with hard shadows.
float ShadowSoftness;

// A flame's own width instead (0: not a flame), set by the pixel shader for the light it draws. What it lights past the corner
// of a house ends softly too, by how close the light passes the corner; of other lights only what passes the end of a wall
// that stands alone does.
static float FlameWidth = 0.0;

// How much wider than that a flame is taken to be where its light passes the end of a wall, such as a doorway's side.
#define FLAME_ENDS 1.5

sampler WorldInfoSampler : register(s3);
sampler EdgeLightSampler : register(s4);
sampler EdgeHeightSampler : register(s5);
sampler CentreHeightSampler : register(s6);

// The windows in the edges (TileGrid.FillTextures): east (xy) and south (zw), the z the lowest
// opening starts at plus 128, and how tall it is plus 32 for each storey over it with another; 0
// for no window. Light passes a window's wall only through its opening.
sampler OpeningSampler : register(s9);

// How wet each world pixel is (WorldLight.fx WetPixelShader), for its gleam in lamplight.
sampler WetSampler : register(s10);
float UseWet;   // 1: lights write that gleam into the light map's alpha

#include "WorldShading.fxh"

#define ANCHOR_LIGHT 6
#define ANCHOR_UNOCCLUDED 7

#define MAX_STEPS 32

// A light keeps to its storey, by height alone: its w carries LIGHT_BAND_BASE plus
// 256 * (ceiling + 128) plus (floor + 128) (WorldAnchor.LightW), ceiling 255 and floor 0 for none.
// It lights nothing at or over the floor or roof above it that is drawn, and nothing a storey or
// more (STOREY_DROP, TileGrid.STOREY_DROP) below the house floor it stands on.
#define LIGHT_BAND_BASE 1024.0

// Added to the w of a window's own light (WorldAnchor.WINDOW_LIGHT): it shines out from the wall it
// is in and does not light that wall's face.
#define WINDOW_LIGHT 131072.0

bool IsWindowLight(float w)
{
	return w > WINDOW_LIGHT;
}
#define NO_CEILING 100000.0
#define STOREY_DROP 15.0

// Windows over one another are this far apart (TileGrid.STOREY).
#define STOREY 20.0
#define LAMP_TALL 13.0

// Walls and trees shade only what is lower than their top (TileGrid.TOP_TOLERANCE).
#define TOP_TOLERANCE 0.5

float4 GridUv(float2 t)
{
	return float4((t + GridSize * 0.5 + 0.5) / GridSize, 0.0, 0.0);
}

// The wall grid at tile (relative to GridCentre) t: (east, south, centre) light, all of it outside the grid; and over 255 how
// many tiles away, along or across, the nearest is that stops any.
float4 GridLight(float2 t)
{
	float4 gridUv = GridUv(t);

	return any(abs(gridUv.xy - 0.5) > 0.5) ? float4(1.0, 1.0, 1.0, 0.0) : tex2Dlod(EdgeLightSampler, gridUv);
}

// The z the east (or else south) edge of tile t spans, which means nothing where it lets all light through. Most do: this is
// read only for those that do not.
float2 GridRange(float2 t, bool east)
{
	float4 range = tex2Dlod(EdgeHeightSampler, GridUv(t)) * 255.0 - 128.0;

	return east ? range.xy : range.zw;
}

// Whether the east (or else south) edge of tile c stops light at height h.
bool EdgeBlocks(float2 c, bool east, float h)
{
	float4 light = GridLight(c);
	bool blocks = false;

	[branch]
	if ((east ? light.r : light.g) < 0.999)
	{
		float2 range = GridRange(c, east);
		blocks = h >= range.x && h <= range.y;
	}

	return blocks;
}

// Share of a blocking edge's effect where the walk crossed it: along is where across the edge
// (0 at its low end, 1 at its high end), h the walk's height there, top the wall's top, t how far
// from the light (0) to the pixel (1). A light ShadowSoftness tiles wide is partly seen past an
// open end of the wall (no wall going on from it, straight on or turning a corner), or over its
// top if it hangs higher than that (over), across a penumbra that widens toward the pixel: sharp
// where a shadow meets its wall, soft further out. Tile k spans k .. k + 1 here: the east edge of c runs along x = c.x + 1, the south
// edge along y = c.y + 1.
// wide: how wide the light is, as the edge sees it.
float EdgeCover(float2 c, bool east, float along, float h, float top, float t, bool over, float wide)
{
	float w = min(wide * (1.0 - t), 1.0);
	float cover = 1.0;

	if (w > 0.01)
	{
		float2 side = east ? float2(0.0, 1.0) : float2(1.0, 0.0);

		// The walls across the line meeting each end: for an east edge the south edges of the
		// tiles on either side of its end, for a south edge the east edges.
		float2 lowA = east ? c - float2(0.0, 1.0) : c - float2(1.0, 0.0);
		float2 lowB = east ? c + float2(1.0, -1.0) : c + float2(-1.0, 1.0);
		float2 highB = east ? c + float2(1.0, 0.0) : c + float2(0.0, 1.0);

		// Only as near to an end as the light is wide does it matter whether the wall goes on from there.
		[branch]
		if (along < w)
		{
			cover = !EdgeBlocks(c - side, east, h) && !EdgeBlocks(lowA, !east, h) && !EdgeBlocks(lowB, !east, h) ? along / w : 1.0;
		}

		[branch]
		if (1.0 - along < w)
		{
			cover = !EdgeBlocks(c + side, east, h) && !EdgeBlocks(c, !east, h) && !EdgeBlocks(highB, !east, h) ? min(cover, (1.0 - along) / w) : cover;
		}

		// About 8 z to a tile. Not for a lamp under the wall's top: burning close under it, in a
		// room's corner, it would shine through between the wall and the roof resting on it.
		cover = min(cover, over ? (top - h) / (w * 8.0) : 1.0);
		cover = smoothstep(0.0, 1.0, saturate(cover));
	}

	return cover;
}

// The same for a flame, which also shines softly past the corner of a house: by how close to it the walk goes, on any of the
// FLAME_WALL pieces of wall before it. way: how the walk goes, of length 1, across the edge and along it. pieces: how many
// lines the walk crosses along the wall until it is past that corner, 0 if there is none; what is in the house until
// then, and its next wall, stops no more of the light.
#define FLAME_WALL 4

float FlameCover(float2 c, bool east, float along, float h, float t, float2 way, out float pieces)
{
	float2 side = east ? float2(0.0, 1.0) : float2(1.0, 0.0);
	float ahead = way.y > 0.0 ? 1.0 : -1.0;
	float away = way.y > 0.0 ? 1.0 - along : along;
	float cover = 1.0;
	bool ends = false;
	pieces = 0.0;

	// How much of the flame is hidden for each tile the walk passes from the end.
	float hides = max(abs(way.x) / max(FlameWidth * (1.0 - t), 0.01), 1.0 / FLAME_WALL);

	// The tiles before and behind the wall, at its end ahead.
	float2 before = way.x > 0.0 ? c : c + side.yx;
	before -= way.y > 0.0 ? float2(0.0, 0.0) : side;

	[loop]
	for (int i = 0; i < FLAME_WALL; i++)
	{
		// A wall that goes on toward the light makes a corner of a room: nothing shines past that. Nor from as far as here.
		if ((away + pieces) * hides >= 1.0 || EdgeBlocks(before, !east, h))
		{
			break;
		}

		pieces += 1.0;

		if (!EdgeBlocks(c + side * ahead * pieces, east, h))
		{
			ends = true;
			break;
		}

		before += side * ahead;
	}

	if (ends)
	{
		// How far from the end the walk passes, across it; none of it is seen from as far as those pieces reach.
		cover = smoothstep(0.0, 1.0, saturate((away + pieces - 1.0) * hides));
	}

	pieces = cover < 1.0 ? pieces : 0.0;

	return cover;
}

// Share of a lamp seen through a window's opening (sill plus 128, and height with storeys) by a walk
// crossing its wall at height h, t of the way from the lamp to the pixel. A lamp shines from
// LAMP_TALL z for each tile it is wide (ShadowSoftness), with the hand and chest it lights up close
// by, so the sill's shadow is a soft one (TileGrid.Opened).
float Opened(float2 opening, float h, float t)
{
	float above = floor(opening.y / 32.0);
	float tall = opening.y - above * 32.0;
	float w = max(1.0, ShadowSoftness * LAMP_TALL * (1.0 - t));
	float over = h + 128.0 - opening.x;
	over -= STOREY * clamp(floor((over - tall * 0.5) / STOREY + 0.5), 0.0, above);

	return saturate((min(over + w * 0.5, tall) - max(over - w * 0.5, 0.0)) / w);
}

// How wide a lamp is taken to be, in tiles, by the sides of a window it shines through: the edges of the
// light it throws out there are sharp at the wall and spread with the way, up to half the window each.
#define WINDOW_SPREAD 1.2

// Share of a lamp seen between the sides of a window by a walk crossing it at along (0..1), t of the way.
float BetweenSides(float along, float t)
{
	return smoothstep(0.0, 1.0, saturate(min(along, 1.0 - along) / clamp(WINDOW_SPREAD * (1.0 - t), 0.01, 0.5)));
}

// How much of a tree's shade falls where a walk ends that goes dir from its start past the tree, whose tile's middle is at tree
// from there (TileGrid.TreeCover): round and soft, not the shape of its tile, and starting behind its trunk.
float TreeCover(float2 tree, float2 dir)
{
	float far = max(length(dir), 0.0001), along = dot(tree, dir) / far;

	return (1.0 - smoothstep(0.08, 0.5, length(tree - dir / far * clamp(along, 0.0, far)))) * smoothstep(0.0, 0.7, far - along);
}

// Share of light from a (the light) reaching b (the pixel), both relative to GridCentre: the
// same walk as TileGrid.Transmission on the CPU, with soft shadow edges (EdgeCover).
float Transmission(float3 a, float3 b)
{
	float2 p = a.xy + 0.5;
	float2 q = b.xy + 0.5;
	float2 cell = floor(p);
	float2 end = floor(q);
	float2 dir = q - p;
	float2 stepDir = float2(dir.x > 0.0 ? 1.0 : -1.0, dir.y > 0.0 ? 1.0 : -1.0);
	float2 absDir = abs(dir);
	float2 tDelta = float2(absDir.x > 0.00001 ? 1.0 / absDir.x : 1e30, absDir.y > 0.00001 ? 1.0 / absDir.y : 1e30);
	float2 tMax;
	tMax.x = absDir.x > 0.00001 ? (dir.x > 0.0 ? cell.x + 1.0 - p.x : p.x - cell.x) / absDir.x : 1e30;
	tMax.y = absDir.y > 0.00001 ? (dir.y > 0.0 ? cell.y + 1.0 - p.y : p.y - cell.y) / absDir.y : 1e30;

	// Solid walls (letting nothing through) in solid; trees, furniture and windows in dimmed,
	// which ShadowFill lifts.
	float solid = 1.0;
	float dimmed = 1.0;
	float2 way = dir / max(length(dir), 0.0001);

	// Past the corner of a house (FlameCover): how many more lines to cross until then, and whether east ones.
	float round = 0.0;
	bool roundEast = false;

	// The grid at the tile the walk is on. Each step reads it once, for the next tile: the line crossed is that one's or this one's.
	float4 here = GridLight(cell);

	[loop]
	for (int i = 0; i < MAX_STEPS; i++)
	{
		// How far off the next thing is that could stop light. None on the rest of the way: there.
		float2 left = abs(end - cell);
		float free = floor(here.a * 255.0 + 0.5);

		if (max(left.x, left.y) < max(free, 1.0) || solid < 0.004)
		{
			break;
		}

		// Straight to the last tile before it could be: as many lines of each kind as the walk crosses until then.
		float2 leaves = tMax + max(free - 1.0, 0.0) * tDelta;
		float2 jump = clamp(ceil((min(leaves.x, leaves.y) - tMax) / tDelta), 0.0, max(free - 1.0, 0.0));
		cell += stepDir * jump;
		tMax += jump * tDelta;
		round = max(round - (roundEast ? jump.x : jump.y), 0.0);

		// The nearer of the next east or south line. One copy of the test for both: two do not fit
		// the registers a pixel shader has.
		bool east = tMax.x < tMax.y;
		float2 axis = east ? float2(1.0, 0.0) : float2(0.0, 1.0);
		float ahead = dot(stepDir, axis);
		float t = dot(tMax, axis);
		float h = lerp(a.z, b.z, t);
		float2 edge = cell + axis * min(ahead, 0.0);
		cell += axis * ahead;
		float4 next = GridLight(cell);
		float4 beside = ahead > 0.0 && free < 1.5 ? here : ahead > 0.0 ? 1.0 : next;
		float3 wall = float3(east ? beside.r : beside.g, 1.0, 0.0);
		here = next;

		bool rounding = FlameWidth > 0.0 && round > 0.5;

		// Into the house and out of it again, through a wall behind that corner: that one does stop it.
		[branch]
		if (rounding && east != roundEast && EdgeBlocks(edge + axis.yx * stepDir * round, east, h))
		{
			solid = 0.0;
		}

		round -= rounding && east == roundEast ? 1.0 : 0.0;

		[branch]
		if (!rounding && wall.x < 0.999)
		{
			wall.yz = GridRange(edge, east);
		}

		[branch]
		if (h >= wall.y && h <= wall.z && b.z < wall.z - TOP_TOLERANCE)
		{
			float along = dot(p + dir * t - edge, axis.yx);

			// Crossed at a slant a flame's edges are as soft as straight on: longer along the wall.
			float wide = max(ShadowSoftness, FlameWidth * FLAME_ENDS / max(abs(dot(way, axis)), 0.3));
			float cover = EdgeCover(edge, east, along, h, wall.z, t, a.z > wall.z, wide);

			[branch]
			if (FlameWidth > 0.0)
			{
				cover = min(cover, FlameCover(edge, east, along, h, t, float2(dot(way, axis), dot(way, axis.yx)), round));
				roundEast = !east;

				// Through a window it would only get into the house.
				wall.x = round > 0.5 ? 0.0 : wall.x;
			}

			if (wall.x < 0.004)
			{
				solid *= 1.0 - cover;
			}
			else
			{
				dimmed *= lerp(1.0, wall.x, cover);

				// Solid wall under a window's sill and over its head.
				float4 openings = floor(tex2Dlod(OpeningSampler, GridUv(edge)) * 255.0 + 0.5);
				openings.xy = east ? openings.xy : openings.zw;
				solid *= openings.y > 0.5 ? lerp(1.0, Opened(openings.xy, h, t) * BetweenSides(along, t), cover) : 1.0;
			}
		}

		tMax += axis * tDelta;

		[branch]
		if (here.b < 0.999 && !(FlameWidth > 0.0 && round > 0.5))
		{
			float2 tall = tex2Dlod(CentreHeightSampler, GridUv(cell)).rg * 255.0 - 128.0;

			if (h >= tall.x && h <= tall.y && b.z < tall.y - TOP_TOLERANCE)
			{
				dimmed *= lerp(1.0, here.b, TreeCover(cell + 0.5 - p, dir));
			}
		}
	}

	float lit = solid * lerp(ShadowFill, 1.0, dimmed);

	return lit < 0.004 ? 0.0 : lit;
}

#ifdef LAMP_MAPS
// What is known of a lamp that stays where it is (Lighting/LampMaps.cs): for each cell around it, and in each channel for some z of height,
// whether all of its light gets there (1), none (0), or only the walk can tell (between). A page has a square for each lamp.
sampler LampMapSampler : register(s13);

#define LAMP_CELLS 64.0      // a side, LampMaps.CELLS
#define LAMP_PAGE float2(16.0, 8.0)
#define LAMP_LEVEL 6.0       // z a channel, LampMaps.LEVEL

// Of the light drawn, set by the pixel shader: what to add to a place times z to have it in cells of its square (xy), cells a tile (z, 0: it
// has no map), and w: 256 times the number of its square plus the height its lowest channel starts at plus 128.
static float4 LampMap = float4(0.0, 0.0, 0.0, 0.0);

// The share of the lamp's light at b, or less than 0: not known.
float KnownLight(float3 b)
{
	float known = -1.0;

	[branch]
	if (LampMap.z > 0.0)
	{
		float2 cell = floor(b.xy * LampMap.z + LampMap.xy);
		float square = floor(LampMap.w / 256.0);
		float level = floor((b.z + 128.0 - (LampMap.w - square * 256.0)) / LAMP_LEVEL);

		if (all(abs(cell - (LAMP_CELLS - 1.0) * 0.5) < LAMP_CELLS * 0.5) && abs(level - 1.5) < 2.0)
		{
			float row = floor(square / LAMP_PAGE.x);
			float2 corner = float2(square - row * LAMP_PAGE.x, row) * LAMP_CELLS;
			float4 all4 = tex2Dlod(LampMapSampler, float4((corner + cell + 0.5) / (LAMP_PAGE * LAMP_CELLS), 0.0, 0.0));
			float share = dot(all4, abs(level - float4(0.0, 1.0, 2.0, 3.0)) < 0.5 ? 1.0 : 0.0);
			known = share > 0.99 ? 1.0 : share < 0.01 ? 0.0 : -1.0;
		}
	}

	return known;
}

float TransmissionOrKnown(float3 a, float3 b)
{
	float lit = KnownLight(b);

	[branch]
	if (lit < 0.0)
	{
		lit = Transmission(a, b);
	}

	return lit;
}
#else
#define TransmissionOrKnown Transmission
#endif

// The storey band of a light from its w: below x or above y it lights nothing. Walls up to a ceiling that is not drawn, with the
// player under it too (WorldAnchor.HIDDEN), are lit to their very tops: z more than y.
#define HIDDEN 0.25

float3 Band(float w)
{
	float3 band = float3(-NO_CEILING, NO_CEILING, 0.0);

	if (w > LIGHT_BAND_BASE * 0.5)
	{
		float hidden = frac(w + 0.0625) > HIDDEN * 0.75 ? 1.0 : 0.0;
		float v = floor(w + 0.0625) - LIGHT_BAND_BASE;
		band.z = hidden;
		v -= IsWindowLight(w) ? WINDOW_LIGHT : 0.0;
		float c = floor(v / 256.0 + 0.5 / 256.0);
		float f = v - c * 256.0;

		if (c < 254.5)
		{
			band.y = c - 128.0 - TOP_TOLERANCE;
		}

		if (f > 0.5)
		{
			band.x = f - 128.0 - STOREY_DROP;
		}
	}

	return band;
}

// How far toward the viewer, in tiles, the walk of light to the ground ends. What is seen of it at a wall's foot is always
// before that wall, which hides the rest. But zoomed in or out a pixel is not in the middle of one of the art's, and its
// place is kept in few digits: it could come out just behind the wall, a bright line along it from the lamps there.
#define WALL_FOOT 0.04

// Share of light from a light at world position lightWorld.xyz (its storey band in w, see Band)
// reaching the world under the pixel at clip-space position pixelPos; 1 where no world was drawn.
float Occlusion(float4 lightWorld, float3 pixelPos)
{
	float2 screenUv = float2(pixelPos.x * 0.5 + 0.5, 0.5 - pixelPos.y * 0.5);
	float4 info = tex2Dlod(WorldInfoSampler, float4(screenUv, 0.0, 0.0));
	float4 surface = tex2Dlod(WorldNormalSampler, float4(screenUv, 0.0, 0.0));
	float3 band = Band(lightWorld.w);

	float lit = 1.0;

	// One return only: fxc fails on an early return here next to a discard in the caller.
	if (info.a > 0.5)
	{
		bool wall = IsWallFace(surface) || IsCutTop(surface);

		if (info.z > band.y + (wall ? band.z : 0.0) || info.z < band.x)
		{
			// Above the floor or roof over the light, or a storey or more under the one it stands on.
			lit = 0.0;
		}
		else if (!IsRoof(surface))
		{
			// Not a roof: one is a sprite per tile spanning several, which a walk would cut into steps.
			info.xy += wall ? 0.0 : WALL_FOOT;
			lit = TransmissionOrKnown(float3(lightWorld.xy - GridCentre, lightWorld.z), info.xyz);
		}
		else if (band.y < NO_CEILING)
		{
			// A lamp under a roof or floor lights no roof: not the eaves hanging lower than where
			// that lies over it, nor the other wings of the house.
			lit = 0.0;
		}
	}

	return lit;
}

// Facing's shape for lamps: how far light wraps round, darkest, brightest.
float3 LightShape;

// A lamp shines from its height down to its foot, not from a point: the ground right under it is
// as bright as its light sprite's middle.
#define LIGHT_STEM 8.0

// How far in front of a wall, in pixels, a window's light must be to light it: all, and none.
#define WINDOW_CLEAR 24.0
#define WINDOW_FLUSH 12.0

// Where in a light's sprite, in pixels from its middle, to read its light for the world under
// pixelPos: as far out as that place truly is from the light, not as it looks on screen. In
// facing, how the surface there takes the light (0 where no world was drawn), and in gleam, how it
// throws it to the viewer when wet.
float2 LightOffset(float4 lightWorld, float3 pixelPos, out float facing, out float gleam)
{
	float4 screenUv = float4(pixelPos.x * 0.5 + 0.5, 0.5 - pixelPos.y * 0.5, 0.0, 0.0);
	float4 info = tex2Dlod(WorldInfoSampler, screenUv);
	float4 surface = tex2Dlod(WorldNormalSampler, screenUv);
	float3 normal = DecodeNormal(surface);
	float3 light = float3(lightWorld.xy - GridCentre, lightWorld.z);
	float3 to = ToFrame(info.xyz - light);
	float stem = LIGHT_STEM * Z_PIXELS;
	float up = max(max(to.z, -stem - to.z), 0.0);
	float flat = length(to.xy);
	float far = sqrt(flat * flat + up * up);

	float3 dir = normalize(-to + float3(0.0, 0.0, 0.01));
	facing = info.a > 0.5 ? Facing(normal, dir, LightShape) : 0.0;

	// No light wraps round onto a roof from under its slope.
	facing *= IsRoof(surface) ? saturate(dot(normal, dir) * 6.0) : 1.0;

	// Nor through a wall onto its other face: a lamp inside shines out of a window, not onto the
	// stones round it outside.
	facing *= IsWallFace(surface) ? saturate(1.0 + dot(normal, dir) * 6.0) : 1.0;

	// A window's light leaves the wall it is in dark: it lies along that wall's face.
	facing *= IsWindowLight(lightWorld.w) ? saturate((dot(normal, -to) - WINDOW_FLUSH) / (WINDOW_CLEAR - WINDOW_FLUSH)) : 1.0;

	// The top of a wall cut open is lit like the room, not left dark for the lamps being under it.
	if (IsCutTop(surface))
	{
		facing = 1.0;
	}

	gleam = UseWet > 0.5 ? Gleam(normal, dir, tex2Dlod(WetSampler, screenUv).gb) * saturate(facing) : 0.0;

	return flat > 0.5 ? to.xy / flat * far : float2(0.0, far);
}

// A light's colour where it falls, with the gleam it leaves on what is wet there in its alpha.
float4 WithGleam(float4 light, float gleam)
{
	return float4(light.rgb, UseWet > 0.5 ? max(light.r, max(light.g, light.b)) * gleam : light.a);
}
