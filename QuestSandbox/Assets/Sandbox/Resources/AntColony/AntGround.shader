// AntGround.shader
// The ant colony's ground, like the original ant sandbox's: dirt with patches of grass, beach sand along the
// water's edge (wet and darker at the waterline, darker again with depth), and bare dirt on steep slopes.
// Baked over the whole pit into a texture (AntColonyGround) a few times a second from the colony's height grid,
// then draped on the sand in place of the contour map (SandSurface.shader's _SandImageTex). Lives in Resources
// so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/AntGround"
{
	Properties
	{
		_HeightTex("Heights (metres)", 2D) = "black" {}
		_DirtTex("Dirt", 2D) = "white" {}
		_GrassTex("Grass", 2D) = "white" {}
		_SandTex("Sand", 2D) = "white" {}
	}

	SubShader
	{
		Cull Off ZWrite Off ZTest Always

		Pass
		{
			CGPROGRAM
			#pragma vertex vert_img
			#pragma fragment frag
			#include "UnityCG.cginc"

			sampler2D _HeightTex;
			float4 _HeightTex_TexelSize;
			sampler2D _DirtTex, _GrassTex, _SandTex;
			float4 _PitSize;     // xy: the pit, metres
			float4 _Tiles;       // metres across one tile: x dirt, y grass, z sand
			float4 _Levels;      // x: the water (metres; below 0 none), y: low, z: high (metres)
			float4 _HeightMap;   // pit uv -> height texture uv: uv * xy + zw (its texels sit on whole sim units)

			float Hash(float2 p)
			{
				float3 q = frac(p.xyx * 0.1031);
				q += dot(q, q.yzx + 33.33);
				return frac((q.x + q.y) * q.z);
			}

			float Noise(float2 p)
			{
				float2 i = floor(p), f = frac(p);
				f = f * f * (3 - 2 * f);
				return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
			}

			float Fbm(float2 p)
			{
				return Noise(p) * 0.55 + Noise(p * 2.1 + 7.3) * 0.3 + Noise(p * 4.3 + 1.7) * 0.15;
			}

			// Two samples at different scales and angles, so the repeat doesn't show.
			float3 Tiled(sampler2D tex, float2 metres, float tile)
			{
				float2 uv = metres / tile;
				float3 a = tex2D(tex, uv).rgb;
				float2 c = uv * 0.37;
				float3 b = tex2D(tex, float2(c.x * 0.8 - c.y * 0.6, c.x * 0.6 + c.y * 0.8) + 0.41).rgb;
				return lerp(a, b, 0.35);
			}

			fixed4 frag(v2f_img i) : SV_Target
			{
				float2 uv = i.uv;
				float2 m = uv * _PitSize.xy;
				float2 huv = uv * _HeightMap.xy + _HeightMap.zw;
				float h = tex2D(_HeightTex, huv).r;
				// The lie of the land over several centimetres: taken from one texel to the next, every ridge and finger
				// mark in the sand cut the grass into streaks.
				float2 r = _HeightMap.xy / _PitSize.xy * 0.035;
				float hx0 = tex2D(_HeightTex, huv - float2(r.x, 0)).r, hx1 = tex2D(_HeightTex, huv + float2(r.x, 0)).r;
				float hz0 = tex2D(_HeightTex, huv - float2(0, r.y)).r, hz1 = tex2D(_HeightTex, huv + float2(0, r.y)).r;
				float steep = length(float2(hx1 - hx0, hz1 - hz0)) / 0.07;

				float3 dirt = Tiled(_DirtTex, m, _Tiles.x);
				float3 grass = Tiled(_GrassTex, m, _Tiles.y);
				float3 sand = Tiled(_SandTex, m, _Tiles.z);

				// Grass in broad patches (10 to 30 cm) with ragged edges; only really steep banks stay bare.
				float n = Noise(m * 6.0 + 3.1) * 0.75 + Noise(m * 13.0 + 11.7) * 0.25;
				n += (Fbm(m * 45.0) - 0.5) * 0.16 - smoothstep(0.7, 1.3, steep) * 0.6;
				float grassy = smoothstep(0.43, 0.51, n);
				// Dirt is a bit darker and redder in the hollows of the noise, so it isn't one flat colour.
				dirt *= lerp(0.85, 1.05, Fbm(m * 23.0 + 5.0));
				float3 ground = lerp(dirt, grass, grassy);

				// Sand along the shore (or the lowest ground when there's no water), with a ragged edge.
				float range = max(0.005, _Levels.z - _Levels.y);
				float shore = _Levels.x >= 0 ? _Levels.x : _Levels.y + range * 0.08;
				float edge = (Fbm(m * 30.0) - 0.5) * range * 0.06;
				float beach = 1 - smoothstep(shore + range * 0.04, shore + range * 0.1, h + edge);
				float3 c = lerp(ground, sand, beach);
				// Wet sand at and below the waterline.
				if (_Levels.x >= 0)
				{
					float wet = 1 - smoothstep(_Levels.x - range * 0.01, _Levels.x + range * 0.025, h);
					c *= lerp(1, 0.62, wet);
					// Under the water, darker and greener the deeper it is (the water sheet is drawn over this).
					float depth = saturate((_Levels.x - h) / (range * 0.3));
					c = lerp(c, float3(0.05, 0.14, 0.16), depth * 0.85);
				}
				return fixed4(c, 1);
			}
			ENDCG
		}
	}
}
