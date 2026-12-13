// AntCutaway.shader
// The faces of the ant nest cutaway (AntNestCutaway): the back, sides and floor of the trench the cutaway frame
// opens in the sand. Soil (sandy, layered, with grit, a darker topsoil under the surface and darker with depth),
// and the nest's tunnels and chambers where they cross the face: dark holes with a rim of packed soil, lighter
// on the floor than the roof. The tunnels are capsules (_Seg: pairs of xyz + radius, tray-local metres, at most
// 128, only the ones near the cut) tested per pixel. The mesh is in tray-local space; uv.x is the sand's height
// above that column, uv.y the face (0 back, 1 side, 2 floor). Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/AntCutaway"
{
	Properties
	{
		_DirtTex("Dirt", 2D) = "white" {}
		_Ambient("Ambient", Range(0, 1)) = 0.72
	}

	SubShader
	{
		Tags { "RenderType" = "Opaque" "Queue" = "Geometry+10" }

		Pass
		{
			Cull Off
			// Marks where the face is what you see, for the see-through tunnels (AntTunnelXray.shader).
			Stencil { Ref 64 WriteMask 64 Pass Replace }
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 3.5
			#include "UnityCG.cginc"

			sampler2D _DirtTex;
			float _Ambient;
			float4 _LightDir;
			// Capsule ends: xyz, w = section + radius (section 0 tunnel, 1 queen, 2 nursery, 3 pantry, 4 rest).
			float4 _Seg[256];
			float _SegCount;

			struct appdata
			{
				float4 vertex : POSITION;
				float3 normal : NORMAL;
				float2 uv : TEXCOORD0;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float3 local : TEXCOORD0;
				float2 info : TEXCOORD1;
				float3 normal : TEXCOORD2;
				float lit : TEXCOORD3;
				UNITY_VERTEX_OUTPUT_STEREO
			};

			// A room's tint (rgb) and how much of it (a): 0 tunnel, 1 queen, 2 nursery, 3 pantry, 4 rest.
			float4 RoomTint(float k)
			{
				return k < 0.5 ? float4(0.19, 0.13, 0.08, 0) : k < 1.5 ? float4(0.42, 0.16, 0.5, 1) : k < 2.5 ? float4(0.18, 0.34, 0.46, 1)
				     : k < 3.5 ? float4(0.16, 0.4, 0.14, 1) : float4(0.45, 0.4, 0.12, 1);
			}

			float Hash(float2 p)
			{
				p = frac(p * float2(0.1031, 0.1030));
				p += dot(p, p.yx + 33.33);
				return frac((p.x + p.y) * p.x);
			}

			float Noise(float2 p)
			{
				float2 i = floor(p), f = frac(p);
				f = f * f * (3 - 2 * f);
				return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
			}

			v2f vert(appdata v)
			{
				v2f o;
				UNITY_SETUP_INSTANCE_ID(v);
				UNITY_INITIALIZE_OUTPUT(v2f, o);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
				o.vertex = UnityObjectToClipPos(v.vertex);
				o.local = v.vertex.xyz;
				o.info = v.uv;
				o.normal = v.normal;
				float3 n = normalize(UnityObjectToWorldNormal(v.normal));
				float3 toLight = length(_LightDir.xyz) > 0.5 ? normalize(_LightDir.xyz) : float3(0, 1, 0);
				o.lit = abs(dot(n, toLight));
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float3 p = i.local;
				float surface = i.info.x;
				bool floorFace = i.info.y > 1.5;
				float depth = max(0, surface - p.y);

				// Where on the face (metres): along it and up it; on the floor, across the bed.
				float3 n = normalize(i.normal);
				float along = dot(p.xz, normalize(float2(-n.z, n.x) + 1e-6));
				float2 uv = floorFace ? p.xz : float2(along, p.y);

				// Soil: sandy layers that wave a little, grit, a darker topsoil and darker with depth.
				float wave = Noise(uv * 40) * 0.006 + Noise(uv * 9 + 3.1) * 0.01;
				float band = sin((p.y + wave) * 420);
				float3 dirt = tex2D(_DirtTex, uv / 0.07).rgb;
				float grain = dot(dirt, float3(0.3, 0.5, 0.2));
				float3 sandy = float3(0.80, 0.67, 0.48) * (0.93 + 0.07 * band);
				float3 loam = float3(0.40, 0.29, 0.19);
				float3 col = lerp(sandy, loam, (1 - smoothstep(0.003, 0.013, depth)) * 0.75);
				col *= lerp(0.8, 1.15, grain);
				col *= lerp(1, 0.78, saturate(depth / 0.09));
				if (floorFace) col *= 0.62;
				// A thin dark line where the face meets the surface.
				col *= floorFace ? 1 : lerp(0.7, 1, smoothstep(0.0, 0.0015, depth));

				// The tunnels crossing the face.
				float best = 1e3, bestR = 1, bestY = 0, bestKa = 0, bestKb = 0, bestT = 0;
				[loop]
				int count = (int)_SegCount;
				for (int k = 0; k < count; k++)
				{
					float4 a = _Seg[k * 2], b = _Seg[k * 2 + 1];
					float3 ab = b.xyz - a.xyz;
					float t = saturate(dot(p - a.xyz, ab) / max(dot(ab, ab), 1e-10));
					float3 c = a.xyz + ab * t;
					float ka = floor(a.w), kb = floor(b.w);
					float r = lerp(a.w - ka, b.w - kb, t);
					float d = length(p - c) - r;
					if (d < best) { best = d; bestR = r; bestY = c.y; bestKa = ka; bestKb = kb; bestT = t; }
				}
				float aa = max(fwidth(best), 1e-5);
				float inside = 1 - saturate(best / aa + 0.5);
				// A rim of packed soil, then the hole: lit on its floor, in shadow under its roof.
				float rim = (1 - saturate(abs(best - 0.0004) / 0.0005)) * (1 - inside);
				col = lerp(col, col * 1.12 + 0.04, rim * 0.7);
				float v = saturate((p.y - bestY) / max(bestR, 1e-4) * 0.5 + 0.5);
				float3 hole = lerp(float3(0.19, 0.13, 0.08), float3(0.05, 0.035, 0.025), v);
				// Rooms a little tinted (as in the see-through view): queen purple, nursery blue, pantry green, rest yellow.
				// Each end has its own section, blended along the piece, so a room fades into its tunnel.
				float4 ra = RoomTint(bestKa), rb = RoomTint(bestKb);
				float4 room = lerp(ra, rb, bestT);
				hole = lerp(hole, room.rgb * lerp(1, 0.45, v), 0.6 * room.a);
				col = lerp(col, hole, inside);

				col *= _Ambient + (1 - _Ambient) * i.lit;
				return fixed4(col, 1);
			}
			ENDCG
		}
	}
}
