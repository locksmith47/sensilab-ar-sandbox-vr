// HandEffect.shader
// Glowing particles and bolts for the hand-triggered simulations (rain, lightning, wind dust). Unlit, vertex
// coloured, with a soft shape made from the UVs so no texture is needed:
//   _Shape 0: round soft dot (particles; stretched billboards make streaks).
//   _Shape 1: soft line across uv.y (LineRenderer bolts), with a bright core.
// Alpha only ever adds to the eye buffer's alpha (never lowers it), so passthrough doesn't leak through the
// sand behind an effect. Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/HandEffect"
{
	Properties
	{
		_Color("Tint", Color) = (1, 1, 1, 1)
		_Shape("Shape (0 dot, 1 line)", Float) = 0
		_Core("Core brightness", Range(0, 4)) = 1
	}
	SubShader
	{
		Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
		Cull Off
		ZWrite Off
		ZTest LEqual
		Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			float4 _Color;
			float _Shape;
			float _Core;

			struct appdata
			{
				float4 vertex : POSITION;
				float4 color : COLOR;
				float2 uv : TEXCOORD0;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float4 color : COLOR;
				float2 uv : TEXCOORD0;
				UNITY_VERTEX_OUTPUT_STEREO
			};

			v2f vert(appdata v)
			{
				v2f o;
				UNITY_SETUP_INSTANCE_ID(v);
				UNITY_INITIALIZE_OUTPUT(v2f, o);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
				o.vertex = UnityObjectToClipPos(v.vertex);
				o.color = v.color * _Color;
				o.uv = v.uv;
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float a;
				float core;
				if (_Shape > 0.5)
				{
					float d = abs(i.uv.y * 2 - 1);
					a = saturate(1 - d);
					a *= a;
					core = saturate(1 - d * 3);
				}
				else
				{
					float d = length(i.uv * 2 - 1);
					a = saturate(1 - d);
					a *= a;
					core = saturate(1 - d * 2.5);
				}
				float4 c = i.color;
				c.rgb = lerp(c.rgb, float3(1, 1, 1), core * saturate(_Core - 1) * 0.5);
				c.a *= a * saturate(_Core);
				return c;
			}
			ENDCG
		}
	}
}
