// AntPortal.shader
// The window of the held nest portal (AntNestCutaway, AntCutawayTool held): where you look through it down onto the
// sand pit, the ground turns to dark soil and the window is marked in the stencil (bit 64), so the see-through
// tunnels, ants and stores (AntTunnelXray.shader, _XrayPortal 1) are drawn only there. Looking through it at
// anything but the pit leaves it clear. Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/AntPortal"
{
	SubShader
	{
		Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" }

		Pass
		{
			ZWrite Off
			ZTest LEqual
			Cull Off
			Stencil { Ref 64 WriteMask 64 Comp Always Pass Replace }
			// The eye buffer's alpha stays 1 so passthrough never shows through.
			Blend SrcAlpha OneMinusSrcAlpha, Zero One
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			float4x4 _PortalWorldToTray;
			// The sand's mean height (tray metres above the bed), and the pit's half size (x, z).
			float _PortalGround;
			float4 _PortalPit;
			float4 _PortalSoil;

			struct appdata
			{
				float4 vertex : POSITION;
				float2 uv : TEXCOORD0;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float3 world : TEXCOORD0;
				float2 uv : TEXCOORD1;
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
				o.uv = v.uv;
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				// Where the line of sight through this pixel meets the ground (a level plane at the sand's mean height).
				float3 e = mul(_PortalWorldToTray, float4(_WorldSpaceCameraPos, 1)).xyz;
				float3 p = mul(_PortalWorldToTray, float4(i.world, 1)).xyz;
				float3 d = p - e;
				if (d.y > -1e-4) discard;
				float t = (_PortalGround - e.y) / d.y;
				if (t <= 0) discard;
				float3 hit = e + d * t;
				float2 over = abs(hit.xz) - _PortalPit.xy;
				float outside = max(over.x, over.y);
				if (outside > 0.01) discard;
				// Soft at the window's edges and the pit's; a little lighter further off, for depth.
				float2 w = abs(i.uv * 2 - 1);
				float edge = (1 - smoothstep(0.88, 1, max(w.x, w.y))) * (1 - smoothstep(-0.01, 0.01, outside));
				float3 soil = _PortalSoil.rgb * lerp(0.8, 1.25, saturate(t * length(d) * 2));
				return fixed4(soil, _PortalSoil.a * edge);
			}
			ENDCG
		}
	}
}
