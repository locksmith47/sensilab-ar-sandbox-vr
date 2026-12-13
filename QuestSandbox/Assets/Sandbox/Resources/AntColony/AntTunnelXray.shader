// AntTunnelXray.shader
// The ant nest cutaway's see-through view (AntNestCutaway): the tunnels and chambers behind the cut face drawn
// as faint 3D tubes (and the ants walking in them as dark shapes), seen through the soil and the sand, so you can
// follow how the holes on the face join up. Instanced; _Color per instance (rgb, a: strength). Only drawn inside
// the box behind the face (_XrayMatrix maps world space into it: |x| < 1 across the frame, z 0 at the face to 1
// at the furthest shown) and fainter the further back. Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/AntTunnelXray"
{
	Properties
	{
		_Strength("Strength", Range(0, 1)) = 0.6
	}

	SubShader
	{
		Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" }

		Pass
		{
			ZWrite Off
			ZTest Always
			Cull Back
			// Colour blended; the eye buffer's alpha stays 1 so passthrough never shows through.
			Blend SrcAlpha OneMinusSrcAlpha, Zero One
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile_instancing
			#include "UnityCG.cginc"

			float4x4 _XrayMatrix;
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
				if (abs(q.x) > 1 || q.z < 0 || q.z > 1) discard;
				// Softly in at the face, out at the back and the sides.
				float fade = smoothstep(0, 0.06, q.z) * (1 - smoothstep(0.55, 1, q.z)) * (1 - smoothstep(0.92, 1, abs(q.x)));
				float3 n = normalize(i.normal);
				float3 view = normalize(_WorldSpaceCameraPos - i.world);
				// Rims read as tube outlines; the light gives them some roundness.
				float rim = pow(1 - saturate(abs(dot(n, view))), 1.5);
				float3 toLight = length(_LightDir.xyz) > 0.5 ? normalize(_LightDir.xyz) : float3(0, 1, 0);
				float lit = 0.6 + 0.4 * saturate(dot(n, toLight));
				float a = i.color.a * _Strength * fade * lerp(0.35, 1, rim);
				return fixed4(i.color.rgb * lit, a);
			}
			ENDCG
		}
	}
}
