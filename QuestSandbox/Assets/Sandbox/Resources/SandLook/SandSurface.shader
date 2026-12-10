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

	struct v2f
	{
		float4 vertex : SV_POSITION;
		float2 uv : TEXCOORD0;
		float3 normal : TEXCOORD1;
		float2 wetUV : TEXCOORD2;
		float2 imageUV : TEXCOORD3;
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

	fixed4 fragSand(v2f i) : SV_Target
	{
		float3 colour = SandAlbedo(i.uv) * SandLighting(i.normal);
		if (_SandImageAmount > 0)
		{
			// Photos already have the sun's shading in them, so the terrain's own lighting is gentler on them
			// (but still there: the heights are exaggerated, and the relief should read in 3D).
			float3 image = tex2D(_SandImageTex, i.imageUV).rgb;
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
