// AntTunnelXray.shader
// The ant nest cutaway's see-through view (AntNestCutaway): the tunnels and chambers behind the cut face drawn
// as faint 3D tubes (and the ants walking in them as dark shapes), seen through the soil and the sand, so you can
// follow how the holes on the face join up. Instanced; _Color per instance (rgb, a: strength). Only drawn inside
// the box behind the face (_XrayMatrix maps world space into it: |x| < 1 across the frame, z 0 at the face to 1
// at the furthest shown) and fainter the further back. With _XrayPortal 1 it's the held portal's view instead:
// _XrayMatrix maps the window to |x|, |y| < 1 with z the distance beyond it, and only the window's pixels draw. Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/AntTunnelXray"
{
	Properties
	{
		_Strength("Strength", Range(0, 1)) = 0.7
	}

	SubShader
	{
		Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" }

		Pass
		{
			ZWrite Off
			ZTest Always
			Cull Back
			// Only where the cut face is what you see (it sets bit 64), so never over the frame, hands or anything
			// else in front of it; and each pixel once (bit 128: the first drawn wins: ants and stores, then
			// tubes), so overlapping tubes and joints don't build up into beads.
			Stencil { Ref 64 ReadMask 192 WriteMask 128 Comp Equal Pass Invert }
			// Colour blended; the eye buffer's alpha stays 1 so passthrough never shows through.
			Blend SrcAlpha OneMinusSrcAlpha, Zero One
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile_instancing
			#include "UnityCG.cginc"

			float4x4 _XrayMatrix;
			float4x4 _XrayWorldToTray;
			// The face's top (tray metres above the bed) at 32 points across it, x = -1..1.
			float4 _XrayTop[8];
			// The tunnel capsules crossing the face (as AntCutaway.shader's _Seg), so open holes stay clear.
			float4 _CutSeg[256];
			float _CutSegCount;
			// 1 while the frame is a held portal (AntPortal.shader marks its window in the stencil).
			float _XrayPortal;
			// The sand's mean height (tray metres), for darkening with depth.
			float _XrayGround;

			float FaceTop(float x)
			{
				float f = saturate(x * 0.5 + 0.5) * 31;
				int i = (int)f;
				int j = min(i + 1, 31);
				float a = _XrayTop[i >> 2][i & 3], b = _XrayTop[j >> 2][j & 3];
				return lerp(a, b, f - i);
			}
			float _Strength;
			float4 _LightDir;

			UNITY_INSTANCING_BUFFER_START(Props)
				UNITY_DEFINE_INSTANCED_PROP(float4, _Color)
			UNITY_INSTANCING_BUFFER_END(Props)

			struct appdata
			{
				float4 vertex : POSITION;
				float3 normal : NORMAL;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float3 world : TEXCOORD0;
				float3 normal : TEXCOORD1;
				float4 color : TEXCOORD2;
				UNITY_VERTEX_OUTPUT_STEREO
			};

			v2f vert(appdata v)
			{
				v2f o;
				UNITY_SETUP_INSTANCE_ID(v);
				UNITY_INITIALIZE_OUTPUT(v2f, o);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
				o.vertex = UnityObjectToClipPos(v.vertex);
				o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
				o.normal = UnityObjectToWorldNormal(v.normal);
				o.color = UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float3 q = mul(_XrayMatrix, float4(i.world, 1)).xyz;
				float fade;
				if (_XrayPortal > 0.5)
				{
					// The held portal: anything beyond the window (the portal quad marked where it is seen), softer
					// towards the window's edges and further away.
					if (q.z < 0 || q.z > 1) discard;
					float3 eyeP = mul(_XrayMatrix, float4(_WorldSpaceCameraPos, 1)).xyz;
					float tp = eyeP.z / (eyeP.z - q.z);
					float2 through = lerp(eyeP.xy, q.xy, tp);
					fade = (1 - smoothstep(0.85, 1, max(abs(through.x), abs(through.y)))) * lerp(1, 0.45, smoothstep(0.15, 1, q.z));
				}
				else
				{
				if (abs(q.x) > 1 || q.z < 0 || q.z > 1) discard;
				// Only seen through the cut face: where the line of sight crosses the face below its top edge, and
				// not through an open tunnel there.
				float3 eye = mul(_XrayMatrix, float4(_WorldSpaceCameraPos, 1)).xyz;
				if (eye.z >= 0) discard;
				float t = eye.z / (eye.z - q.z);
				float3 hit = lerp(eye, q, t);
				if (abs(hit.x) > 1 || hit.y < 0 || hit.y > FaceTop(hit.x)) discard;
				float3 hitTray = mul(_XrayWorldToTray, float4(lerp(_WorldSpaceCameraPos, i.world, t), 1)).xyz;
				int count = (int)_CutSegCount;
				[loop]
				for (int k = 0; k < count; k++)
				{
					float4 a = _CutSeg[k * 2], b = _CutSeg[k * 2 + 1];
					float3 ab = b.xyz - a.xyz;
					float s = saturate(dot(hitTray - a.xyz, ab) / max(dot(ab, ab), 1e-10));
					if (length(hitTray - (a.xyz + ab * s)) < lerp(frac(a.w), frac(b.w), s)) discard;
				}
				// Softly in at the face, fainter the further back, out at the sides.
				fade = smoothstep(0, 0.05, q.z) * lerp(1, 0.2, smoothstep(0.1, 1, q.z)) * (1 - smoothstep(0.92, 1, abs(q.x)));
				}
				float3 n = normalize(i.normal);
				float3 view = normalize(_WorldSpaceCameraPos - i.world);
				// Rims read as tube outlines; the light gives them some roundness.
				float rim = pow(1 - saturate(abs(dot(n, view))), 1.5);
				float3 toLight = length(_LightDir.xyz) > 0.5 ? normalize(_LightDir.xyz) : float3(0, 1, 0);
				float lit = 0.6 + 0.4 * saturate(dot(n, toLight));
				// Strong ones (ants, stores: alpha over 1) are solid shapes; tubes are mostly outline.
				float body = lerp(lerp(0.35, 1, rim), 1, saturate(i.color.a - 1));
				float a = saturate(i.color.a * _Strength * fade * body);
				// Further back is darker too, so crossing tunnels read in depth.
				// (By depth below the ground, so lifting the portal doesn't change it.)
				float below = _XrayGround - mul(_XrayWorldToTray, float4(i.world, 1)).y;
				float deep = lerp(1, 0.45, smoothstep(0.01, 0.08, below));
				return fixed4(i.color.rgb * lit * deep, a);
			}
			ENDCG
		}
	}
}
