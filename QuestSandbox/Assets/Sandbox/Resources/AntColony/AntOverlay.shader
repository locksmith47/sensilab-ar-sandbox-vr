// AntOverlay.shader
// The ant colony's see-through layers (AntColonyRenderer), drawn over the sand: pass 0 is the water (a flat
// sheet at the water level; the sand above it hides it), pass 1 the scent trails (a mesh lying on the sand,
// coloured from the scent texture: R food trail, G alarm, B home trail). Lives in Resources so it is included in
// builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/AntOverlay"
{
	Properties
	{
		_MainTex("Scent", 2D) = "black" {}
		_Color("Water", Color) = (0.15, 0.4, 0.7, 0.6)
		_Strength("Scent strength", Range(0, 4)) = 1.3
	}

	CGINCLUDE
	#include "UnityCG.cginc"

	sampler2D _MainTex;
	float4 _Color;
	float _Strength;
	float4 _LightDir;

	struct appdata
	{
		float4 vertex : POSITION;
		float2 uv : TEXCOORD0;
		UNITY_VERTEX_INPUT_INSTANCE_ID
	};

	struct v2f
	{
		float4 vertex : SV_POSITION;
		float2 uv : TEXCOORD0;
		float3 world : TEXCOORD1;
		UNITY_VERTEX_OUTPUT_STEREO
	};

	v2f vert(appdata v)
	{
		v2f o;
		UNITY_SETUP_INSTANCE_ID(v);
		UNITY_INITIALIZE_OUTPUT(v2f, o);
		UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
		o.vertex = UnityObjectToClipPos(v.vertex);
		o.uv = v.uv;
		o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
		return o;
	}
	ENDCG

	SubShader
	{
		Tags { "RenderType" = "Transparent" "Queue" = "Transparent" }

		// Water.
		Pass
		{
			ZWrite Off
			Cull Off
			Blend SrcAlpha OneMinusSrcAlpha
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment fragWater
			fixed4 fragWater(v2f i) : SV_Target
			{
				// A slight glint towards the light, and less see-through at a glancing angle.
				float3 view = normalize(_WorldSpaceCameraPos - i.world);
				float3 toLight = length(_LightDir.xyz) > 0.5 ? normalize(_LightDir.xyz) : float3(0, 1, 0);
				float3 n = float3(0, 1, 0);
				float spec = pow(saturate(dot(reflect(-toLight, n), view)), 40) * 0.6;
				float fres = pow(1 - saturate(abs(view.y)), 3);
				float a = saturate(_Color.a + fres * 0.35);
				return fixed4(_Color.rgb + spec, a);
			}
			ENDCG
		}

		// Scent trails.
		Pass
		{
			ZWrite Off
			Cull Off
			Offset -1, -1
			Blend SrcAlpha OneMinusSrcAlpha
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment fragScent
			fixed4 fragScent(v2f i) : SV_Target
			{
				float3 s = saturate(tex2D(_MainTex, i.uv).rgb * _Strength);
				// Food trail yellow-green, alarm red, home trail blue.
				float3 food = float3(0.95, 0.85, 0.1), alarm = float3(1.0, 0.15, 0.1), home = float3(0.25, 0.55, 1.0);
				float total = s.r + s.g + s.b;
				if (total < 0.02) discard;
				float3 rgb = (food * s.r + alarm * s.g + home * s.b) / total;
				// The home trail is everywhere ants have walked: show it faintly, and food and alarm trails strongly.
				float a = max(max(smoothstep(0.15, 0.8, s.r), smoothstep(0.15, 0.8, s.g)), smoothstep(0.45, 1.0, s.b) * 0.45) * 0.8;
				if (a < 0.02) discard;
				return fixed4(rgb, a);
			}
			ENDCG
		}
	}
}
