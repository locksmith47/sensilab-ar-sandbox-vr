// SphWater.shader
// Draws the SPH water mode's water on the sand (Scripts/SphWater/SphFluid.cs).
//   Pass 0 "Surface": the smooth water surface, one instance per grid quad with water at a corner (an indirect
//     draw from SphFluid.compute's Gather), each vertex lifted to the sand plus the water there. Clear and pale
//     where shallow, deeper blue where deep, with a moving ripple, sky reflection, a sun glint and white foam
//     where it runs fast.
//   Pass 1 "Drops": water above the surface (held in a hand, splashing, raining) as soft overlapping blobs
//     that blend into one mass, streaked along their motion, fading out as they reach the surface so nothing
//     pops; or every particle when "Show particles" is on.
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

			fixed4 frag(v2f i) : SV_Target
			{
				float depth = i.water.x;
				clip(depth - _MinShow);
				float2 flow = i.water.yz;
				float speed = i.water.w;

				// Ripples: small waves drifting with the flow (tray-local), stronger where it moves. A few sines (cheap:
				// this runs for every water pixel of both eyes).
				float t = _Time.y;
				float2 p = i.local * 90 - flow * t * 60;
				float2 ripple = float2(sin(p.x * 1.3 + t * 3.1 + sin(p.y * 0.7)), sin(p.y * 1.1 - t * 2.7 + sin(p.x * 0.9)));
				ripple += float2(sin(p.y * 2.3 + p.x * 0.6 - t * 4.1), sin(p.x * 2.1 - p.y * 0.8 + t * 3.7)) * 0.5;
				float rippleAmount = 0.05 + saturate(speed * 1.5) * 0.12;
				float3 right = normalize(mul((float3x3)_TrayToWorld, float3(1, 0, 0)));
				float3 fwd = normalize(mul((float3x3)_TrayToWorld, float3(0, 0, 1)));
				float3 n = normalize(normalize(i.normal) + (right * ripple.x + fwd * ripple.y) * rippleAmount);

				float3 toCam = normalize(_WorldSpaceCameraPos - i.world);
				float3 toLight = normalize(_LightDir.xyz);
				float ndl = saturate(dot(n, toLight));
				float f1 = 1 - saturate(dot(n, toCam));
				float f2 = f1 * f1;
				float fresnel = 0.04 + 0.96 * f2 * f2 * f1;
				float spec = saturate(dot(n, normalize(toLight + toCam)));
				spec *= spec; spec *= spec; spec *= spec; spec *= spec; spec *= spec; spec *= spec; spec *= spec;   // ^128
				float glint = spec * 1.4;

				float deep = 1 - exp(-depth / 0.025);
				float3 body = lerp(_Shallow.rgb, _Deep.rgb, deep) * (_Ambient + (1 - _Ambient) * ndl);
				float3 c = lerp(body, _Sky.rgb, fresnel * 0.6) + glint;

				// Foam where it runs fast, in moving patches.
				// (Broad, slow patches: fine sine patterns read as stripes.)
				float2 fp = i.local * 25 - flow * t * 12;
				float patch = sin(fp.x + t * 0.6 + sin(fp.y * 0.7)) * sin(fp.y * 0.9 - t * 0.4 + sin(fp.x * 0.5));
				float foam = saturate((speed - 0.3) * 3) * smoothstep(0.1, 0.8, patch);
				c = lerp(c, float3(0.95, 0.97, 1.0), foam * 0.45);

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
			ZWrite Off
			ZTest LEqual
			Blend SrcAlpha OneMinusSrcAlpha, Zero One

			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
			#include "UnityCG.cginc"

			StructuredBuffer<float4> _Pos;
			StructuredBuffer<float4> _Vel;
			Texture2D<float4> _Display;   // surface height, depth, flow x, flow z (SphFluid.compute)
			float4 _Size;
			float4 _Grid;
			float4x4 _TrayToWorld;
			float _DropRadius;
			float _Spacing;
			float _MinShow;
			float _ShowAll;
			float _FreeLife;              // seconds a drop thrown out of the tray lives
			float4 _LightDir;
			float4 _Shallow, _Deep, _Sky;

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float2 corner : TEXCOORD0;   // -1..1 across the blob, x along its streak
				float fade : TEXCOORD1;
				float3 world : TEXCOORD2;
			};

			v2f vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
			{
				v2f o;
				uint k = vid % 6;
				float2 corner = float2(k == 1 || k == 2 || k == 4 ? 1 : -1, k == 2 || k == 4 || k == 5 ? 1 : -1);
				o.corner = corner;
				float4 pw = _Pos[iid];
				float3 local = pw.xyz;
				float fade;
				if (pw.w < 0)
				{
					// Gone (its slot waits to be reused).
					fade = 0;
				}
				else if (pw.w > 0)
				{
					// Thrown out of the tray (w = 1 + its age): a lone drop, so drawn bigger and more solid than
					// the overlapping blobs of held water, fading away near the end of its life.
					fade = 1.8 * (1 - smoothstep(_FreeLife * 0.5, _FreeLife, pw.w - 1));
				}
				else
				{
					// Water that has joined the surface is drawn by it: blobs fade out as they reach it, so nothing
					// pops, and water above it (held in a hand, splashing, raining) stays liquid-looking blobs.
					float2 g = (local.xz + _Grid.zw) / _Grid.xy;
					int2 n = clamp(int2(round(g)), int2(0, 0), int2(_Size.xy) - 1);
					float4 d = _Display.Load(int3(n, 0));
					// Measured from the water surface or, where it's dry, from a particle resting on the sand, so a drop
					// that has just landed or splashes a little is already hidden (it joins the surface a frame or two
					// later) and only water well above it shows.
					float rest = max(d.x, d.x - d.y + _Spacing * 0.5);
					float above = local.y - rest;
					fade = _ShowAll > 0.5 ? 1 : smoothstep(_Spacing * 1.2, _Spacing * 3.2, above);
				}
				o.fade = fade;
				if (fade < 0.01)
				{
					o.vertex = float4(0, 0, 2, 1);   // zero-area: nothing drawn
					o.world = 0;
					return o;
				}

				// A camera-facing quad, stretched along the motion so fast drops read as streaks, not balls.
				float3 centre = mul(_TrayToWorld, float4(local, 1)).xyz;
				float3 vel = mul((float3x3)_TrayToWorld, _Vel[iid].xyz);
				float3 toCam = normalize(_WorldSpaceCameraPos - centre);
				float3 along = vel - toCam * dot(vel, toCam);
				float speed = length(along);
				along = speed > 1e-4 ? along / speed : UNITY_MATRIX_V[1].xyz;
				float3 across = normalize(cross(toCam, along));
				float radius = _DropRadius * (pw.w > 0 ? 1.6 : 1);
				float stretch = 1 + min(speed * 0.035, 0.03) / radius;
				float3 world = centre + along * corner.x * radius * stretch + across * corner.y * radius;
				o.vertex = mul(UNITY_MATRIX_VP, float4(world, 1));
				o.world = world;
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float r2 = dot(i.corner, i.corner);
				clip(1 - r2);
				// Soft-edged blobs that overlap their neighbours and blend into one mass of water, lit as if
				// they were a rounded surface: body colour, sky at the rim, a sun glint.
				float3 n = float3(i.corner, sqrt(1 - r2));
				float rim = 1 - n.z;
				float3 body = lerp(_Shallow.rgb, _Deep.rgb, 0.45);
				float3 h = normalize(float3(-0.35, 0.55, 0.75));
				float spec = saturate(dot(n, h));
				spec *= spec; spec *= spec; spec *= spec; spec *= spec; spec *= spec;   // ^32
				float3 c = lerp(body, _Sky.rgb, rim * rim * 0.7) + spec * 0.7;
				float edge = 1 - r2;
				// About as see-through as the pooled water's shallows.
				float alpha = saturate(edge * edge * 1.6) * (0.42 + 0.25 * rim) * i.fade;
				return fixed4(c, alpha);
			}
			ENDCG
		}
	}
}
