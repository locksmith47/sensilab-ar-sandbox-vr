// SphWater.shader
// Draws the SPH water mode's water on the sand (Scripts/SphWater/SphFluid.cs).
//   Pass 0 "Surface": the smooth water surface, one instance per grid quad with water at a corner (an indirect
//     draw from SphFluid.compute's Gather), each vertex lifted to the sand plus the water there. Clear and pale
//     where shallow, deeper blue where deep, with a moving ripple, sky reflection, a sun glint and white foam
//     where it runs fast.
//   Pass 1 "Drops": a camera-facing round drop per particle in the air (spray, falling rain), or every particle
//     when "Show particles" is on.
// Colour blends over the sand but the eye buffer's alpha is left alone, so the passthrough never shows through
// the water. Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/SphWater"
{
	Properties
	{
		_Shallow("Shallow", Color) = (0.45, 0.78, 0.86, 1)
		_Deep("Deep", Color) = (0.04, 0.22, 0.42, 1)
		_Sky("Sky reflection", Color) = (0.75, 0.86, 0.95, 1)
		_Ambient("Ambient", Range(0, 1)) = 0.5
	}
	SubShader
	{
		Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

		Pass
		{
			Name "Surface"
			Cull Off
			ZWrite On
			ZTest LEqual
			Blend SrcAlpha OneMinusSrcAlpha, Zero One

			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
			#include "UnityCG.cginc"

			StructuredBuffer<uint> _Cells;
			Texture2D<float4> _Display;   // surface height, depth, flow x, flow z (SphFluid.compute)
			float4 _Size;
			float4x4 _TrayToWorld;
			float4 _Grid;                  // node spacing x, z; half the pit's size x, z
			float _MinShow;
			float4 _LightDir;
			float4 _Shallow, _Deep, _Sky;
			float _Ambient;

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float4 water : TEXCOORD0;    // depth, flow x, flow z, speed
				float3 normal : TEXCOORD1;
				float3 world : TEXCOORD2;
				float2 local : TEXCOORD3;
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
				uint k = vid % 6;
				int2 corner = int2(k == 1 || k == 2 || k == 4 ? 1 : 0, k == 2 || k == 4 || k == 5 ? 1 : 0);
				int2 n = c + corner;
				float4 d = _Display.Load(int3(n, 0));

				float dx = (SurfaceAt(n + int2(1, 0)) - SurfaceAt(n - int2(1, 0))) / (2 * _Grid.x);
				float dz = (SurfaceAt(n + int2(0, 1)) - SurfaceAt(n - int2(0, 1))) / (2 * _Grid.y);
				float3 normalLocal = normalize(float3(-dx, 1, -dz));

				float2 local = float2(n) * _Grid.xy - _Grid.zw;
				float4 world = mul(_TrayToWorld, float4(local.x, d.x, local.y, 1));
				v2f o;
				o.vertex = mul(UNITY_MATRIX_VP, world);
				o.water = float4(d.y, d.z, d.w, length(d.zw));
				o.normal = normalize(mul((float3x3)_TrayToWorld, normalLocal));
				o.world = world.xyz;
				o.local = local;
				return o;
			}

			float Hash(float2 p)
			{
				p = frac(p * float2(123.34, 456.21));
				p += dot(p, p + 45.32);
				return frac(p.x * p.y);
			}

			float Noise(float2 p)
			{
				float2 i = floor(p), f = frac(p);
				f = f * f * (3 - 2 * f);
				return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float depth = i.water.x;
				clip(depth - _MinShow);
				float2 flow = i.water.yz;
				float speed = i.water.w;

				// Ripples: small waves drifting with the flow (tray-local), stronger where it moves.
				float t = _Time.y;
				float2 p = i.local * 90 - flow * t * 60;
				float2 ripple = float2(sin(p.x * 1.3 + t * 3.1 + sin(p.y * 0.7)), sin(p.y * 1.1 - t * 2.7 + sin(p.x * 0.9)));
				ripple += (float2(Noise(p * 0.6 + t), Noise(p * 0.6 - t + 7.3)) - 0.5) * 2;
				float rippleAmount = 0.05 + saturate(speed * 1.5) * 0.12;
				float3 right = normalize(mul((float3x3)_TrayToWorld, float3(1, 0, 0)));
				float3 fwd = normalize(mul((float3x3)_TrayToWorld, float3(0, 0, 1)));
				float3 n = normalize(normalize(i.normal) + (right * ripple.x + fwd * ripple.y) * rippleAmount);

				float3 toCam = normalize(_WorldSpaceCameraPos - i.world);
				float3 toLight = normalize(_LightDir.xyz);
				float ndl = saturate(dot(n, toLight));
				float fresnel = 0.04 + 0.96 * pow(1 - saturate(dot(n, toCam)), 5);
				float glint = pow(saturate(dot(n, normalize(toLight + toCam))), 120) * 1.4;

				float deep = 1 - exp(-depth / 0.025);
				float3 body = lerp(_Shallow.rgb, _Deep.rgb, deep) * (_Ambient + (1 - _Ambient) * ndl);
				float3 c = lerp(body, _Sky.rgb, fresnel * 0.6) + glint;

				// Foam where it runs fast, in moving patches.
				float foam = saturate((speed - 0.18) * 4) * smoothstep(0.45, 0.75, Noise(p * 0.35 + t * 0.5));
				c = lerp(c, float3(0.95, 0.97, 1.0), foam * 0.8);

				// Thin at the edges, more opaque with depth; foam and glints are solid.
				float alpha = lerp(0.35, 0.88, deep) + fresnel * 0.2;
				alpha *= saturate((depth - _MinShow) / 0.002);
				alpha = saturate(max(alpha, max(foam * 0.9, saturate(glint))));
				return fixed4(c, alpha);
			}
			ENDCG
		}

		Pass
		{
			Name "Drops"
			Cull Off
			ZWrite On
			ZTest LEqual
			Blend SrcAlpha OneMinusSrcAlpha, Zero One

			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
			#include "UnityCG.cginc"

			StructuredBuffer<float4> _Pos;
			StructuredBuffer<float4> _Vel;
			StructuredBuffer<uint> _Flags;
			float4x4 _TrayToWorld;
			float _DropRadius;
			float _ShowAll;
			float4 _LightDir;
			float4 _Shallow, _Deep;

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float2 corner : TEXCOORD0;
				float speed : TEXCOORD1;
			};

			v2f vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
			{
				v2f o;
				uint k = vid % 6;
				float2 corner = float2(k == 1 || k == 2 || k == 4 ? 1 : -1, k == 2 || k == 4 || k == 5 ? 1 : -1);
				o.corner = corner;
				o.speed = length(_Vel[iid].xyz);
				if (_ShowAll < 0.5 && _Flags[iid] == 0)
				{
					// Pooled: part of the surface, so no drop. A zero-area triangle draws nothing.
					o.vertex = float4(0, 0, 2, 1);
					return o;
				}
				float3 centre = mul(_TrayToWorld, float4(_Pos[iid].xyz, 1)).xyz;
				float3 right = UNITY_MATRIX_V[0].xyz;
				float3 up = UNITY_MATRIX_V[1].xyz;
				float3 world = centre + (right * corner.x + up * corner.y) * _DropRadius;
				o.vertex = mul(UNITY_MATRIX_VP, float4(world, 1));
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float r2 = dot(i.corner, i.corner);
				clip(1 - r2);
				// Shade as a little sphere lit from above-ish.
				float3 n = float3(i.corner, sqrt(1 - r2));
				float light = 0.55 + 0.45 * saturate(dot(n, normalize(float3(-0.4, 0.6, 0.7))));
				float3 c = lerp(_Shallow.rgb, _Deep.rgb, 0.35) * light;
				c += pow(saturate(dot(n, normalize(float3(-0.3, 0.5, 0.8)))), 30) * 0.6;
				c = lerp(c, float3(0.92, 0.96, 1.0), saturate((i.speed - 0.8) * 0.6));
				return fixed4(c, 0.9);
			}
			ENDCG
		}
	}
}
