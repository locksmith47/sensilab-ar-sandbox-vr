// Lava.shader
// Draws volcano mode's lava and cooled rock on the sand (Scripts/Volcano/LavaFlow.cs). One instance per grid
// quad that has lava or rock at a corner (an indirect draw from LavaFlow.compute's Gather), each vertex lifted
// to the sand plus the lava there. Molten lava glows yellow to red as it cools, with a dark crust spreading
// over it in plates whose cracks still glow; cold rock is dark basalt lit like the sand. Opaque, alpha 1, so the
// passthrough never shows through. Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/Lava"
{
	Properties
	{
		_RockColour("Rock", Color) = (0.11, 0.10, 0.10, 1)
		_Ambient("Ambient", Range(0, 1)) = 0.45
	}
	SubShader
	{
		Tags { "Queue" = "Geometry" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
		Cull Off
		ZWrite On
		ZTest LEqual

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
			#include "UnityCG.cginc"

			StructuredBuffer<uint> _Cells;
			Texture2D<float4> _Display;   // surface height, molten, rock, temperature or -rock age (LavaFlow.compute)
			float4 _Size;        // nodes across x, y
			float4x4 _TrayToWorld;
			float4 _Grid;        // node spacing x, y (tray-local), half the pit's size x, y
			float _Bias;
			float _MinShow;
			float4 _LightDir;    // towards the light, world
			float4 _RockColour;
			float _Ambient;

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float4 state : TEXCOORD0;
				float3 normal : TEXCOORD1;
				float2 local : TEXCOORD2;
			};

			float SurfaceAt(int2 n)
			{
				n = clamp(n, int2(0, 0), int2(_Size.xy) - 1);
				return _Display.Load(int3(n, 0)).x;
			}

			v2f vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
			{
				uint cell = _Cells[iid];
				uint across = (uint)(_Size.x + 0.5);
				int2 c = int2(cell % across, cell / across);
				// Two triangles: (0,0) (1,0) (1,1) and (0,0) (1,1) (0,1).
				uint k = vid % 6;
				int2 corner = int2(k == 1 || k == 2 || k == 4 ? 1 : 0, k == 2 || k == 4 || k == 5 ? 1 : 0);
				int2 n = c + corner;
				float4 d = _Display.Load(int3(n, 0));
				float height = d.x;

				float dx = (SurfaceAt(n + int2(1, 0)) - SurfaceAt(n - int2(1, 0))) / (2 * _Grid.x);
				float dz = (SurfaceAt(n + int2(0, 1)) - SurfaceAt(n - int2(0, 1))) / (2 * _Grid.y);
				float3 normalLocal = normalize(float3(-dx, 1, -dz));

				float2 local = float2(n) * _Grid.xy - _Grid.zw;
				float4 world = mul(_TrayToWorld, float4(local.x, height + _Bias, local.y, 1));
				v2f o;
				o.vertex = mul(UNITY_MATRIX_VP, world);
				o.state = float4(d.y, max(d.w, 0), d.z, max(-d.w, 0));
				o.normal = normalize(mul((float3x3)_TrayToWorld, normalLocal));
				o.local = local;
				return o;
			}

			float Hash(float2 p)
			{
				p = frac(p * float2(123.34, 456.21));
				p += dot(p, p + 45.32);
				return frac(p.x * p.y);
			}

			// Cellular noise: distance to the nearest of a jittered grid of points, and to the second nearest
			// (plates with cracks between them).
			float2 Cells2(float2 p)
			{
				float2 i = floor(p), f = frac(p);
				float d1 = 8, d2 = 8;
				[unroll] for (int y = -1; y <= 1; y++)
				[unroll] for (int x = -1; x <= 1; x++)
				{
					float2 o = float2(x, y);
					float2 h = float2(Hash(i + o), Hash(i + o + 17.1));
					float d = length(o + h - f);
					if (d < d1) { d2 = d1; d1 = d; }
					else if (d < d2) d2 = d;
				}
				return float2(d1, d2);
			}

			float3 HotColour(float t)
			{
				float3 c = lerp(float3(0.30, 0.02, 0.0), float3(0.80, 0.09, 0.01), saturate(t / 0.35));
				c = lerp(c, float3(1.0, 0.36, 0.03), saturate((t - 0.35) / 0.3));
				c = lerp(c, float3(1.0, 0.68, 0.20), saturate((t - 0.7) / 0.3));
				return c;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float molten = i.state.x, temp = i.state.y, rock = i.state.z, age = i.state.w;
				clip(molten + rock - _MinShow);
				float3 n = normalize(i.normal);
				float light = _Ambient + (1 - _Ambient) * saturate(dot(n, normalize(_LightDir.xyz)));
				float3 rockLit = _RockColour.rgb * light;
				// Fresh rock still glows dull red for a few seconds.
				rockLit += float3(0.5, 0.06, 0.0) * exp(-age / 2.5) * 0.6;

				// Crust plates: as the lava cools, plates (cells) cover more of it; their cracks stay hot.
				float2 cells = Cells2(i.local * 70 + _Time.y * float2(0.05, 0.03));
				float crack = saturate((cells.y - cells.x) * 6);          // 0 on the cracks, 1 in the plates
				float crustCover = saturate(1.35 - temp * 1.5);            // fresh lava: a few rafts; cooling: most
				float edge = saturate(1 - molten / 0.004);                  // thin edges of a flow crust first
				float crust = smoothstep(0.1, 0.35, crack) * saturate(crustCover + edge * 0.6);
				float flicker = 0.9 + 0.1 * sin(_Time.y * 7 + i.local.x * 90 + i.local.y * 60);
				float3 hot = HotColour(temp) * flicker;
				float3 crustLit = lerp(_RockColour.rgb * 1.3, float3(0.25, 0.08, 0.04), 0.3) * light;
				float3 lava = lerp(hot, crustLit, crust);

				float moltenShare = saturate(molten / max(molten + rock, 1e-5) * 3);
				float3 c = lerp(rockLit, lava, moltenShare);
				return fixed4(c, 1);
			}
			ENDCG
		}
	}
}
