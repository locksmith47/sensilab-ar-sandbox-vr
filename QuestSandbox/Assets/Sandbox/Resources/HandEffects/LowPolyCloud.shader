// LowPolyCloud.shader
// The cloud that builds under a hand before it rains (HandSimTrigger): flat-shaded low-poly puffs, lit from
// above with a soft ambient, tinted by _Color (alpha fades it in). Alpha only ever adds to the eye buffer's
// alpha, so the passthrough never shows through it. Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/LowPolyCloud"
{
	Properties
	{
		_Color("Tint", Color) = (1, 1, 1, 1)
	}
	SubShader
	{
		Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
		Cull Back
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

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float3 normal : TEXCOORD0;
			};

			v2f vert(appdata_base v)
			{
				v2f o;
				o.vertex = UnityObjectToClipPos(v.vertex);
				o.normal = UnityObjectToWorldNormal(v.normal);
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float3 n = normalize(i.normal);
				float key = saturate(dot(n, normalize(float3(0.3, 1, 0.2))));
				float fill = saturate(dot(n, normalize(float3(-0.5, 0.2, -0.6)))) * 0.25;
				float light = 0.55 + 0.45 * key + fill;
				return fixed4(_Color.rgb * light, _Color.a);
			}
			ENDCG
		}
	}
}
