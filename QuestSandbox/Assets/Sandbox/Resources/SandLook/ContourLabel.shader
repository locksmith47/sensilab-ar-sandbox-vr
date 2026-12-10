// ContourLabel.shader
// Contour height labels drawn in the headset as text facing the viewer (VRContourLabels), from a font's glyph
// texture. Blends the colour only: blending alpha too would lower the eye buffer's alpha, and on Quest the
// passthrough shows through wherever it's below 1.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/ContourLabel"
{
	Properties
	{
		_MainTex("Font Texture", 2D) = "white" {}
		_Color("Text Color", Color) = (1, 1, 1, 1)
	}
	SubShader
	{
		Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }
		Lighting Off
		Cull Off
		ZWrite Off
		ZTest LEqual
		Offset -1, -1
		Blend SrcAlpha OneMinusSrcAlpha, Zero One

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			sampler2D _MainTex;
			float4 _MainTex_ST;
			fixed4 _Color;

			struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
			struct v2f { float4 vertex : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };

			v2f vert(appdata v)
			{
				v2f o;
				o.vertex = UnityObjectToClipPos(v.vertex);
				o.color = v.color * _Color;
				o.uv = TRANSFORM_TEX(v.uv, _MainTex);
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				fixed4 c = i.color;
				c.a *= tex2D(_MainTex, i.uv).a;
				return c;
			}
			ENDCG
		}
	}
}
