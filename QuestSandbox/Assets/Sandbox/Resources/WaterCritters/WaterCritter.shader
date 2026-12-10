// WaterCritter.shader
// The water simulation's boats, fish and splashes (WaterCritters.cs), drawn instanced on the tray. Vertex
// coloured, flat lit from _LightDir (towards the light) plus ambient, both faces drawn and the face towards the
// light lit (the meshes are tiny and partly single sheets). Vertex alpha 1 tints with the instance _Color.
// Pass 0 is opaque (alpha 1, so the passthrough never shows through); pass 1 blends by _Color.a (splash rings).
// Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/WaterCritter"
{
	Properties
	{
		_Ambient("Ambient", Range(0, 1)) = 0.5
	}

	CGINCLUDE
	#include "UnityCG.cginc"

	float4 _LightDir;
	float _Ambient;

	UNITY_INSTANCING_BUFFER_START(Props)
		UNITY_DEFINE_INSTANCED_PROP(float4, _Color)
	UNITY_INSTANCING_BUFFER_END(Props)

	struct appdata
	{
		float4 vertex : POSITION;
		float3 normal : NORMAL;
		float4 color : COLOR;
		UNITY_VERTEX_INPUT_INSTANCE_ID
	};

	struct v2f
	{
		float4 vertex : SV_POSITION;
		float4 color : COLOR;
		UNITY_VERTEX_OUTPUT_STEREO
	};

	v2f vert(appdata v)
	{
		v2f o;
		UNITY_SETUP_INSTANCE_ID(v);
		UNITY_INITIALIZE_OUTPUT(v2f, o);
		UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
		float4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
		float3 rgb = v.color.a > 0.5 ? v.color.rgb * tint.rgb : v.color.rgb;
		float3 n = normalize(UnityObjectToWorldNormal(v.normal));
		float3 toLight = length(_LightDir.xyz) > 0.5 ? normalize(_LightDir.xyz) : float3(0, 1, 0);
		float d = dot(n, toLight);
		float lit = d > 0 ? d : -d * 0.7;
		o.vertex = UnityObjectToClipPos(v.vertex);
		o.color = float4(rgb * (_Ambient + (1 - _Ambient) * lit), tint.a);
		return o;
	}
	ENDCG

	SubShader
	{
		Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }

		Pass
		{
			Cull Off
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment fragOpaque
			#pragma multi_compile_instancing
			fixed4 fragOpaque(v2f i) : SV_Target
			{
				return fixed4(i.color.rgb, 1);
			}
			ENDCG
		}

		Pass
		{
			Cull Off
			ZWrite Off
			Blend SrcAlpha OneMinusSrcAlpha
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment fragFade
			#pragma multi_compile_instancing
			fixed4 fragFade(v2f i) : SV_Target
			{
				return fixed4(i.color.rgb, i.color.a);
			}
			ENDCG
		}
	}
}
