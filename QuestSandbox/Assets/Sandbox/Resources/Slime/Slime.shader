// Slime.shader
// Draws slime mode's trails on the sand (Scripts/Slime/SlimeSim.cs): a grid over the sandpit, each vertex lifted
// to the sand (the sim's terrain texture), coloured by the trail texture: each species its own colour, thin
// trails see-through, thick veins solid and bright at the core. Alpha blends the colour only, so the eye
// buffer's alpha (the passthrough) isn't touched. Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/Slime"
{
	Properties
	{
		_Gain("Gain", Range(0.01, 2)) = 0.45
		_Opacity("Opacity", Range(0, 1)) = 0.92
		_Ambient("Ambient", Range(0, 1)) = 0.75
	}
	SubShader
	{
		Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
		Cull Off
		ZWrite Off
		ZTest LEqual
		Blend SrcAlpha OneMinusSrcAlpha, Zero One

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
			#include "UnityCG.cginc"

			Texture2D<float> _Terrain;      // tray-local height of each trail cell (SlimeSim.compute)
			sampler2D _Trail;               // species 0..3 trail strength, bilinear
			float4 _TrailSize;              // cells across x, y
			float4 _Grid;                   // vertices across x, y; half the pit's size x, y (metres)
			float4x4 _TrayToWorld;
			float _Bias;
			float4 _LightDir;
			float4 _Colour0, _Colour1, _Colour2, _Colour3;
			float _Gain, _Opacity, _Ambient;

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float2 uv : TEXCOORD0;
				float3 normal : TEXCOORD1;
			};

			float HeightAt(float2 uv)
			{
				// Bilinear by hand (the terrain is a float texture, which mobile GPUs may not filter).
				float2 f = uv * _TrailSize.xy - 0.5;
				int2 i = int2(floor(f));
				float2 t = f - i;
				int2 hi = int2(_TrailSize.xy) - 1;
				float h00 = _Terrain.Load(int3(clamp(i, 0, hi), 0));
				float h10 = _Terrain.Load(int3(clamp(i + int2(1, 0), 0, hi), 0));
				float h01 = _Terrain.Load(int3(clamp(i + int2(0, 1), 0, hi), 0));
				float h11 = _Terrain.Load(int3(clamp(i + int2(1, 1), 0, hi), 0));
				return lerp(lerp(h00, h10, t.x), lerp(h01, h11, t.x), t.y);
			}

			v2f vert(uint vid : SV_VertexID)
			{
				uint across = (uint)(_Grid.x + 0.5);
				uint quad = vid / 6;
				uint k = vid % 6;
				int2 c = int2(quad % (across - 1), quad / (across - 1));
				// Two triangles: (0,0) (1,0) (1,1) and (0,0) (1,1) (0,1).
				int2 corner = int2(k == 1 || k == 2 || k == 4 ? 1 : 0, k == 2 || k == 4 || k == 5 ? 1 : 0);
				float2 uv = float2(c + corner) / (_Grid.xy - 1);
				float h = HeightAt(uv);
				float2 d = 1.0 / (_Grid.xy - 1);
				float dx = (HeightAt(uv + float2(d.x, 0)) - HeightAt(uv - float2(d.x, 0))) / (4 * d.x * _Grid.z);
				float dz = (HeightAt(uv + float2(0, d.y)) - HeightAt(uv - float2(0, d.y))) / (4 * d.y * _Grid.w);
				float2 local = (uv - 0.5) * 2 * _Grid.zw;
				float4 world = mul(_TrayToWorld, float4(local.x, h + _Bias, local.y, 1));
				v2f o;
				o.vertex = mul(UNITY_MATRIX_VP, world);
				o.uv = uv;
				o.normal = normalize(mul((float3x3)_TrayToWorld, normalize(float3(-dx, 1, -dz))));
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float4 t = max(tex2D(_Trail, i.uv), 0);
				float total = t.x + t.y + t.z + t.w;
				float cover = 1 - exp(-total * _Gain);
				clip(cover - 0.03);
				float3 colour = (t.x * _Colour0.rgb + t.y * _Colour1.rgb + t.z * _Colour2.rgb + t.w * _Colour3.rgb)
				                / max(total, 1e-4);
				// Thin film darker and more see-through; the thickest veins pale a little at the core.
				colour *= lerp(0.55, 1.0, cover);
				colour = lerp(colour, float3(1, 0.97, 0.85), saturate((total - 10) / 20) * 0.35);
				float light = _Ambient + (1 - _Ambient) * saturate(dot(normalize(i.normal), normalize(_LightDir.xyz)));
				return fixed4(colour * light, cover * _Opacity);
			}
			ENDCG
		}
	}
}
