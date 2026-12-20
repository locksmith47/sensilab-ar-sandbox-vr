// SandSurface.shader
// Lit sand for the headset view of the sandbox terrain (drawn by SandboxVRCamera with the same procedural mesh
// as the map shaders). Lives in Resources so it is included in builds and found with Resources.Load.
//   Pass 0 "SandOnly":     opaque sand, for when the map overlay is off.
//   Pass 1 "OverlayShade": multiplies what's already drawn (the map) by the terrain's lighting, so slopes read in 3D.
//   Pass 2 "SandBlend":    sand blended over the map at _SandAlpha (1 - the map's opacity).
// Normals come from the neighbouring vertices, so any shader the simulations put on the terrain gets the
// same lighting.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/SandSurface"
{
	Properties
	{
		_SandTex("Sand Albedo", 2D) = "white" {}
		_SandTint("Sand Tint", Color) = (1, 1, 1, 1)
		_SandTiling("Tiles across the pit (fine xy, coarse zw)", Vector) = (4, 4, 1.1, 1.1)
		_SandLightDir("Direction to the light (world)", Vector) = (0, 0.8, -0.6, 0)
		_SandAmbient("Ambient", Range(0, 1)) = 0.42
		_SandAlpha("Sand Alpha", Range(0, 1)) = 1
		_OverlayShading("Overlay Shading", Range(0, 1)) = 0.6
	}

	CGINCLUDE
	#include "UnityCG.cginc"

	StructuredBuffer<float3> VertexBuffer;
	StructuredBuffer<float2> UVBuffer;
	float4x4 Mat_Object2World;
	int MeshWidth;

	sampler2D _SandTex;
	float4 _SandTint;
	float4 _SandTiling;
	float4 _SandLightDir;
	float _SandAmbient;
	float _SandAlpha;
	float _OverlayShading;
	// Wet sand (the garden): a 0..1 wetness map over the pit, darkening the sand. _SandWetAmount is a global left
	// at 0 (no effect) unless the garden is running; _SandWetMatrix maps world space to the map's uv (in .xz).
	sampler2D _SandWetTex;
	float4x4 _SandWetMatrix;
	float _SandWetAmount;
	// Real-world imagery (satellite or street map) draped over the sand in place of its texture. _SandImageAmount
	// is a global left at 0 unless a real place is loaded; _SandImageMatrix maps world space to the image's uv (.xz).
	sampler2D _SandImageTex;
	float4x4 _SandImageMatrix;
	float _SandImageAmount;
	// Dig layers. _SandRefTex: the starting surface (heights 0..1 over the pit); _SandRefMatrix: world -> (u, metres
	// above the bed, v). _SandLayers: x on, y tray metres per unit of height, z tray metres per metre of real ground
	// (0 = plain sand), w how much the imagery tints the topsoil.
	sampler2D _SandRefTex;
	float4x4 _SandRefMatrix;
	float4 _SandLayers;
	// Contour lines over real imagery: x on, y metres between major lines, z minor divisions (minor lines + 1),
	// w line width in pixels.
	float4 _SandContours;
	// The ant nest cutaway (AntNestCutaway): sand inside its box is cut away. _SandCutMatrix maps world space into
	// the box (inside: |x| < 1, 0 < z < 1, any y). Only compiled in while a cut is on (global keyword SANDBOX_CUT),
	// so the sand keeps early depth testing the rest of the time.
	float4x4 _SandCutMatrix;
	// Scent trails (the ant colony), painted on the sand itself so they can't cut into it: R food trail, G alarm,
	// B home trail, over the pit. _SandScentAmount is their strength, 0 = none.
	sampler2D _SandScentTex;
	float _SandScentAmount;
	// The trails' colour, and how strongly it covers the ground (alpha).
	float4 SandScent(float2 pit)
	{
		float3 s = saturate(tex2Dlod(_SandScentTex, float4(pit, 0, 0)).rgb * _SandScentAmount);
		// Food trail yellow-green, alarm violet (the colour of the panicking ants that lay it), home trail blue.
		float3 food = float3(0.95, 0.85, 0.1), alarm = float3(0.75, 0.2, 1.0), home = float3(0.25, 0.55, 1.0);
		float3 rgb = (food * s.r + alarm * s.g + home * s.b) / max(1e-3, s.r + s.g + s.b);
		// The home trail is everywhere ants have walked: show it faintly, and food and alarm trails strongly.
		float a = max(max(smoothstep(0.15, 0.8, s.r), smoothstep(0.15, 0.8, s.g)), smoothstep(0.45, 1.0, s.b) * 0.45) * 0.8;
		return float4(rgb, a);
	}

	void SandCut(float3 world)
	{
	#ifdef SANDBOX_CUT
		float3 q = mul(_SandCutMatrix, float4(world, 1)).xyz;
		if (abs(q.x) < 1 && q.z > 0 && q.z < 1) discard;
	#endif
	}

	float3 ContourLines(float3 colour, float metresAboveBed)
	{
		if (_SandContours.x <= 0 || _SandContours.y <= 0) return colour;
		float h = metresAboveBed / _SandContours.y;
		float width = _SandContours.w;
		float major = abs(frac(h + 0.5) - 0.5) / max(1e-5, fwidth(h));
		float majorLine = 1 - saturate(major - width * 0.5);
		float hm = h * _SandContours.z;
		float minor = abs(frac(hm + 0.5) - 0.5) / max(1e-5, fwidth(hm));
		float minorLine = _SandContours.z > 1.5 ? (1 - saturate(minor - width * 0.35)) : 0;
		colour *= lerp(1, 0.55, minorLine * (1 - majorLine));
		return lerp(colour, float3(0.06, 0.05, 0.04), majorLine * 0.85);
	}

	struct v2f
	{
		float4 vertex : SV_POSITION;
		float2 uv : TEXCOORD0;
		float3 normal : TEXCOORD1;
		float2 wetUV : TEXCOORD2;
		float2 imageUV : TEXCOORD3;
		float3 refPos : TEXCOORD4;   // (u, metres above the bed, v)
		float3 worldPos : TEXCOORD5;
	};

	// Same triangle layout as SandboxShaderHelper.cginc's GetVertexID.
	uint SandVertexID(uint id)
	{
		uint triIndex = id % 6;
		uint triNumber = id / 6;
		uint w = (uint)MeshWidth;
		uint x = triNumber % (w - 1);
		uint y = triNumber / (w - 1);
		uint vertexIndex = x + y * w;

		uint vI;
		[branch] switch (triIndex) {
			case 0: vI = vertexIndex + w; break;
			case 1: vI = vertexIndex + 1; break;
			case 2: vI = vertexIndex; break;
			case 3: vI = vertexIndex + w + 1; break;
			case 4: vI = vertexIndex + 1; break;
			default: vI = vertexIndex + w; break;
		}
		return vI;
	}

	float3 SandWorldPos(uint i)
	{
		return mul(Mat_Object2World, float4(VertexBuffer[i], 1.0f)).xyz;
	}

	v2f vert(uint id : SV_VertexID)
	{
		uint vi = SandVertexID(id);
		uint count, stride;
		VertexBuffer.GetDimensions(count, stride);
		uint w = (uint)MeshWidth;
		uint x = vi % w;
		uint iL = x > 0 ? vi - 1 : vi;
		uint iR = x + 1 < w ? vi + 1 : vi;
		uint iD = vi >= w ? vi - w : vi;
		uint iU = vi + w < count ? vi + w : vi;

		// Same expression as the map shaders, so the depths match for the blended passes.
		float4 world = mul(Mat_Object2World, float4(VertexBuffer[vi], 1.0f));

		// Cross product of the two tangents, in world space (so the vertical exaggeration is taken into account),
		// turned to face the sandbox's up (sandbox space has larger z = lower).
		float3 up = normalize(mul((float3x3)Mat_Object2World, float3(0, 0, -1)));
		float3 n = cross(SandWorldPos(iU) - SandWorldPos(iD), SandWorldPos(iR) - SandWorldPos(iL));
		n = dot(n, up) < 0 ? -n : n;

		v2f o;
		o.vertex = mul(UNITY_MATRIX_VP, world);
		o.uv = UVBuffer[vi];
		o.normal = n + up * 1e-7;   // never zero length
		o.wetUV = mul(_SandWetMatrix, world).xz;
		o.imageUV = mul(_SandImageMatrix, world).xz;
		o.refPos = mul(_SandRefMatrix, world).xyz;
		o.worldPos = world.xyz;
		return o;
	}

	// 0..1: ambient plus Lambert from the key light.
	float SandLighting(float3 normal)
	{
		float3 n = normalize(normal);
		float diffuse = saturate(dot(n, normalize(_SandLightDir.xyz)));
		return _SandAmbient + (1 - _SandAmbient) * diffuse;
	}

	// Two samples of the tiling texture at different scales, the coarse one rotated, so the repeat doesn't show.
	float3 SandAlbedo(float2 uv)
	{
		float3 fine = tex2D(_SandTex, uv * _SandTiling.xy).rgb;
		float2 c = uv * _SandTiling.zw;
		float2 coarseUV = float2(c.x * 0.8 - c.y * 0.6, c.x * 0.6 + c.y * 0.8) + 0.37;
		float3 coarse = tex2D(_SandTex, coarseUV).rgb;
		return lerp(fine, coarse, 0.35) * _SandTint.rgb;
	}

	float LayerHash(float3 p)
	{
		p = frac(p * 0.3183099 + 0.1);
		p *= 17.0;
		return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
	}
	// Smooth 3D value noise, 0..1.
	float LayerNoise(float3 p)
	{
		float3 i = floor(p);
		float3 f = frac(p);
		f = f * f * (3 - 2 * f);
		return lerp(lerp(lerp(LayerHash(i), LayerHash(i + float3(1, 0, 0)), f.x),
		                 lerp(LayerHash(i + float3(0, 1, 0)), LayerHash(i + float3(1, 1, 0)), f.x), f.y),
		            lerp(lerp(LayerHash(i + float3(0, 0, 1)), LayerHash(i + float3(1, 0, 1)), f.x),
		                 lerp(LayerHash(i + float3(0, 1, 1)), LayerHash(i + float3(1, 1, 1)), f.x), f.y), f.z);
	}

#ifdef ANT_BURROWS
	// An ant nest the sand has been dug away from (AntBurrows): the tunnels and chambers its surface cuts through, as
	// capsules (pairs of xyz + radius, tray metres), and the eggs and food lying in them (xyz + radius).
	// _BurrowCount: capsules, things, the pit's size. _BurrowMid and _BurrowHalf: the box they're all in.
	float4 _BurrowSeg[80];
	float4 _BurrowItem[24];
	float4 _BurrowItemColour[24];
	float4 _BurrowCount;
	float4 _BurrowMid;
	float4 _BurrowHalf;

	// How far `p` is from the nearest capsule's wall (negative inside one), and the middle of it there.
	float BurrowWall(float3 p, out float3 middle)
	{
		float best = 1e3;
		middle = p;
		int count = (int)_BurrowCount.x;
		[loop]
		for (int k = 0; k < count; k++)
		{
			float4 a = _BurrowSeg[k * 2], ab = _BurrowSeg[k * 2 + 1] - a;
			float t = saturate(dot(p - a.xyz, ab.xyz) / max(dot(ab.xyz, ab.xyz), 1e-10));
			float3 c = a.xyz + ab.xyz * t;
			float d = length(p - c) - (a.w + ab.w * t);
			if (d < best) { best = d; middle = c; }
		}
		return best;
	}

	// What's seen through the sand's surface at a point on it (refPos), and how much it covers the sand (alpha): from
	// there the line of sight goes on through the hollow to its wall, or to something lying in it.
	float4 Burrow(float3 refPos)
	{
		float4 seen = 0;
		float2 size = _BurrowCount.zw;
		float3 p = float3((refPos.x - 0.5) * size.x, refPos.y, (refPos.z - 0.5) * size.y);
		float3 away = abs(p - _BurrowMid.xyz) - _BurrowHalf.xyz;
		[branch]
		if (max(away.x, max(away.y, away.z)) <= 0)
		{
			float3 middle;
			float ragged = (LayerNoise(p * 450.0) - 0.5) * 0.0016;
			float d = BurrowWall(p, middle) + ragged;
			const float Rim = 0.002;
			float3 soil = float3(0.40, 0.28, 0.18);
			float lit = saturate(_SandLightDir.y);
			// Damp, packed soil round the opening.
			[branch]
			if (d > 0)
			{
				seen = float4(soil * 0.62 * (0.6 + 0.5 * lit), (1 - smoothstep(0.2, 1, saturate(d / Rim))) * 0.85);
			}
			else
			{
				float3 eye = mul(_SandRefMatrix, float4(_WorldSpaceCameraPos, 1)).xyz;
				eye = float3((eye.x - 0.5) * size.x, eye.y, (eye.z - 0.5) * size.y);
				float3 look = normalize(p - eye);
				float gone = 0;
				float3 q = p;
				[loop]
				for (int i = 0; i < 12; i++)
				{
					gone += max(-d, 0.0004);
					q = p + look * gone;
					d = BurrowWall(q, middle);
					if (d > -0.0002) break;
				}
				float3 n = normalize(middle - q + float3(0, 1e-5, 0));
				float3 colour = soil * (0.75 + 0.5 * LayerNoise(q * 700.0));

				int things = (int)_BurrowCount.y;
				[loop]
				for (int k = 0; k < things; k++)
				{
					float4 s = _BurrowItem[k];
					float3 to = p - s.xyz;
					float b = dot(to, look), c = dot(to, to) - s.w * s.w, h = b * b - c;
					if (h < 0) continue;
					float at = -b - sqrt(h);
					if (at < 0 || at > gone) continue;
					gone = at;
					n = (to + look * at) / s.w;
					colour = _BurrowItemColour[k].rgb;
				}

				float3 light = mul((float3x3)_SandRefMatrix, _SandLightDir.xyz) * float3(size.x, 1, size.y);
				float shade = 0.4 + 0.6 * saturate(dot(n, normalize(light)));
				// Darker further in.
				shade *= lerp(0.16, 1, exp(-gone * 70.0));
				seen = float4(colour * shade, 1);
			}
		}
		return seen;
	}
#endif

	// How far this point is dug below the starting surface, in tray metres (negative: piled above it), and a
	// 0..1 wobble so layer boundaries aren't flat contour bands. One texture read and one noise per pixel.
	float DugMetres(v2f i, out float wobble)
	{
		float refMetres = tex2Dlod(_SandRefTex, float4(i.refPos.xz, 0, 0)).r * _SandLayers.y;
		wobble = LayerNoise(i.worldPos * 9.0);
		return refMetres - i.refPos.y;
	}

	// Plain sand: 1 where undug, darker (damp, then wet) deeper down. Also used to darken the contour map.
	float SandDamp(float dug, float wobble)
	{
		float cm = dug * 100.0 + (wobble - 0.5) * 1.5;
		return lerp(1.0, 0.7, smoothstep(0.8, 3.0, cm)) * lerp(1.0, 0.8, smoothstep(5.0, 10.0, cm));
	}

	// One of a few rock beds (sandstone, ironstone, shale, limestone), picked at random per bed.
	float3 Bed(float index)
	{
		float h = LayerHash(float3(index, 7.31, 2.17));
		// Earthy and fairly dark: lit, and next to the photo, lighter beds read as pastel.
		float3 sandstone = float3(0.48, 0.30, 0.14), ironstone = float3(0.38, 0.15, 0.07);
		float3 shale = float3(0.26, 0.21, 0.17), limestone = float3(0.44, 0.37, 0.26);
		return lerp(lerp(sandstone, ironstone, step(0.3, h)), lerp(shale, limestone, step(0.75, h)), step(0.55, h));
	}

	// What's dug into (or piled on) the surface: blends `colour` (the sand or imagery, unlit) towards the layer
	// at this depth below the starting surface. grain: the sand texture's brightness, for texture. image: the
	// imagery's colour here, which tints the topsoil (_SandLayers.w of it, with the green taken out).
	// Straight-line maths: the only branch is on a uniform (layers on / plain sand), the same for every pixel.
	float3 DigLayers(float3 colour, v2f i, float grain, float3 image)
	{
		if (_SandLayers.x <= 0) return colour;
		float wobble;
		float dug = DugMetres(i, wobble);
		if (_SandLayers.z <= 0)
			return lerp(colour, colour * SandDamp(dug, wobble) * float3(0.97, 0.98, 1.0), smoothstep(0.002, 0.006, dug));

		// A real place: depths in real metres, but never thinner than LayerMinTray (tray metres per real metre)
		// so the layers can be seen when a big area squashes the real depths to nothing.
		const float LayerMinTray = 0.0025;
		float ground = max(0, dug) / max(_SandLayers.z, LayerMinTray) + (wobble - 0.5) * 1.5;
		float3 soil = float3(0.26, 0.18, 0.11), subsoil = float3(0.45, 0.29, 0.16);
		float3 clay = float3(0.47, 0.33, 0.20), rock = float3(0.29, 0.26, 0.23);
		// Topsoil from the photo: its brightness and warmth, never its green (a forest isn't green underneath).
		float3 dirt = float3(image.r, min(image.g, (image.r + image.b) * 0.5 + 0.02), image.b);
		float lum = dot(image, float3(0.3, 0.5, 0.2));
		soil = lerp(soil, lerp(soil * (0.7 + 0.8 * lum), dirt * 0.85, 0.45), _SandLayers.w);
		float3 layer = lerp(soil, subsoil, smoothstep(1.0, 3.0, ground));
		layer = lerp(layer, clay, smoothstep(5.0, 8.0, ground));
		// Then beds of assorted rock, a few metres each, over plain grey rock deeper down.
		float bedPos = (ground - 8.0) / 3.5 + wobble * 0.6;
		float3 beds = Bed(floor(bedPos)) * (0.85 + 0.15 * sin(bedPos * 6.2832));
		layer = lerp(layer, beds, smoothstep(8.0, 10.0, ground));
		layer = lerp(layer, rock * (0.85 + 0.3 * wobble), smoothstep(22.0, 30.0, ground));
		layer = lerp(layer, subsoil, step(dug, 0));   // spoil piled on top
		float show = smoothstep(0.002, 0.006, abs(dug));
		// The photo's lighting (up to 1.12x) is applied after this, so keep layers a touch darker than wanted.
		return lerp(colour, layer * (0.7 + 0.25 * grain), show);
	}

	fixed4 fragSand(v2f i) : SV_Target
	{
		SandCut(i.worldPos);
		float3 albedo = SandAlbedo(i.uv);
		float grain = dot(albedo, float3(0.3, 0.5, 0.2)) / max(1e-3, dot(_SandTint.rgb, float3(0.3, 0.5, 0.2)));
		float3 image = tex2D(_SandImageTex, i.imageUV).rgb;
		float3 colour = DigLayers(albedo, i, grain, image) * SandLighting(i.normal);
		if (_SandImageAmount > 0)
		{
			// Photos already have the sun's shading in them, so the terrain's own lighting is gentler on them
			// (but still there: the heights are exaggerated, and the relief should read in 3D). Dug or piled
			// ground shows its layers instead of the photo.
			image = DigLayers(image, i, grain, image);
			image = ContourLines(image, i.refPos.y);
			float diffuse = saturate(dot(normalize(i.normal), normalize(_SandLightDir.xyz)));
			colour = lerp(colour, image * lerp(0.62, 1.12, diffuse), _SandImageAmount);
		}
		if (_SandWetAmount > 0)
		{
			float wet = tex2D(_SandWetTex, i.wetUV).r * _SandWetAmount;
			colour *= lerp(1, float3(0.42, 0.37, 0.34), saturate(wet));
		}
		if (_SandScentAmount > 0)
		{
			float4 scent = SandScent(i.refPos.xz);
			colour = lerp(colour, scent.rgb, scent.a);
		}
	#ifdef ANT_BURROWS
		float4 burrow = Burrow(i.refPos);
		colour = lerp(colour, burrow.rgb, burrow.a);
	#endif
		return fixed4(colour, _SandAlpha);   // SandOnly is drawn with _SandAlpha = 1
	}

	// The scent trails and dug-open nests alone, for over the contour map.
	fixed4 fragScent(v2f i) : SV_Target
	{
		SandCut(i.worldPos);
		float4 c = _SandScentAmount > 0 ? SandScent(i.refPos.xz) : 0;
	#ifdef ANT_BURROWS
		float4 burrow = Burrow(i.refPos);
		c = lerp(c, float4(burrow.rgb, 1), burrow.a);
	#endif
		return c;
	}

	fixed4 fragShade(v2f i) : SV_Target
	{
		SandCut(i.worldPos);
		float shade = lerp(1, SandLighting(i.normal), _OverlayShading);
		// Dug plain sand darkens the contour map over it too (the sand under a 90% map barely shows).
		if (_SandLayers.x > 0 && _SandLayers.z <= 0)
		{
			float wobble;
			float dug = DugMetres(i, wobble);
			shade *= lerp(1, SandDamp(dug, wobble), smoothstep(0.002, 0.006, dug));
		}
		return fixed4(shade, shade, shade, 1);
	}
	ENDCG

	SubShader
	{
		Tags { "RenderType"="Opaque" "Queue"="Geometry" }
		LOD 100
		Cull Off

		Pass
		{
			Name "SandOnly"
			ZWrite On
			ZTest LEqual
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment fragSand
			#pragma target 4.5
			#pragma multi_compile _ SANDBOX_CUT
			#pragma multi_compile _ ANT_BURROWS
			ENDCG
		}

		Pass
		{
			Name "OverlayShade"
			ZWrite Off
			ZTest LEqual
			Offset -1, -1
			// Colour: multiply. Alpha: set to 1, so the map's own alpha can't let passthrough show through.
			Blend DstColor Zero, One Zero
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment fragShade
			#pragma target 4.5
			#pragma multi_compile _ SANDBOX_CUT
			ENDCG
		}

		Pass
		{
			Name "SandBlend"
			ZWrite Off
			ZTest LEqual
			Offset -1, -1
			// Blend the colour only. Blending alpha too lowered the eye buffer's alpha (0.9 map over sand left
			// ~0.91), and on Quest the passthrough layer shows through wherever alpha is below 1.
			Blend SrcAlpha OneMinusSrcAlpha, Zero One
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment fragSand
			#pragma target 4.5
			#pragma multi_compile _ SANDBOX_CUT
			ENDCG
		}

		Pass
		{
			Name "Scent"
			ZWrite Off
			ZTest LEqual
			Offset -1, -1
			Blend SrcAlpha OneMinusSrcAlpha, Zero One
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment fragScent
			#pragma target 4.5
			#pragma multi_compile _ SANDBOX_CUT
			#pragma multi_compile _ ANT_BURROWS
			ENDCG
		}
	}
}
