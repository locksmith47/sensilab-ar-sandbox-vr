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
	// (0 = plain sand).
	sampler2D _SandRefTex;
	float4x4 _SandRefMatrix;
	float4 _SandLayers;
	// Contour lines over real imagery: x on, y metres between major lines, z minor divisions (minor lines + 1),
	// w line width in pixels.
	float4 _SandContours;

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

	// What's dug into (or piled on) the surface: blends `colour` (the sand or imagery, unlit) towards the layer
	// at this depth below the starting surface. grain: the sand texture's brightness, for texture.
	float3 DigLayers(float3 colour, v2f i, float grain)
	{
		if (_SandLayers.x <= 0) return colour;
		float refMetres = tex2Dlod(_SandRefTex, float4(i.refPos.xz, 0, 0)).r * _SandLayers.y;
		float dug = refMetres - i.refPos.y;   // tray metres below the start (negative: piled above it)
		// Wobble the boundaries so the layers aren't flat contour bands.
		float wobble = LayerNoise(i.worldPos * 22.0) - 0.5;
		float3 layer;
		float show;
		if (_SandLayers.z > 0)
		{
			// A real place: depths in real metres.
			float ground = max(0, dug) / _SandLayers.z + wobble * 1.5;
			float3 soil = float3(0.30, 0.22, 0.15), subsoil = float3(0.55, 0.36, 0.22);
			float3 clay = float3(0.60, 0.49, 0.36), rock = float3(0.34, 0.33, 0.32);
			layer = lerp(soil, subsoil, smoothstep(1.0, 3.0, ground));
			layer = lerp(layer, clay, smoothstep(6.0, 12.0, ground));
			// Rock, with darker beds through it.
			float beds = (0.8 + 0.2 * sin((ground + wobble * 6.0) * 0.6)) * (0.75 + 0.5 * LayerNoise(i.worldPos * 90.0));
			layer = lerp(layer, rock * beds, smoothstep(20.0, 35.0, ground));
			if (dug < 0) layer = subsoil;   // spoil piled on top
			show = smoothstep(0.002, 0.006, abs(dug));
		}
		else
		{
			// Sand: damp a couple of centimetres down, wet and darker deeper.
			float cm = dug * 100.0 + wobble * 1.2;
			layer = colour * lerp(1.0, 0.72, smoothstep(1.5, 4.0, cm));
			layer *= lerp(1.0, 0.75, smoothstep(6.0, 12.0, cm));
			layer = lerp(layer, layer * float3(0.92, 0.95, 1.0), smoothstep(6.0, 12.0, cm));
			show = smoothstep(0.003, 0.008, dug);
			return lerp(colour, layer, show);
		}
		return lerp(colour, layer * (0.6 + 0.6 * grain), show);
	}

	fixed4 fragSand(v2f i) : SV_Target
	{
		float3 albedo = SandAlbedo(i.uv);
		float grain = dot(albedo, float3(0.3, 0.5, 0.2)) / max(1e-3, dot(_SandTint.rgb, float3(0.3, 0.5, 0.2)));
		float3 colour = DigLayers(albedo, i, grain) * SandLighting(i.normal);
		if (_SandImageAmount > 0)
		{
			// Photos already have the sun's shading in them, so the terrain's own lighting is gentler on them
			// (but still there: the heights are exaggerated, and the relief should read in 3D). Dug or piled
			// ground shows its layers instead of the photo.
			float3 image = tex2D(_SandImageTex, i.imageUV).rgb;
			image = DigLayers(image, i, grain);
			image = ContourLines(image, i.refPos.y);
			float diffuse = saturate(dot(normalize(i.normal), normalize(_SandLightDir.xyz)));
			colour = lerp(colour, image * lerp(0.62, 1.12, diffuse), _SandImageAmount);
		}
		if (_SandWetAmount > 0)
		{
			float wet = tex2D(_SandWetTex, i.wetUV).r * _SandWetAmount;
			colour *= lerp(1, float3(0.42, 0.37, 0.34), saturate(wet));
		}
		return fixed4(colour, _SandAlpha);   // SandOnly is drawn with _SandAlpha = 1
	}

	fixed4 fragShade(v2f i) : SV_Target
	{
		float shade = lerp(1, SandLighting(i.normal), _OverlayShading);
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
			ENDCG
		}
	}
}
