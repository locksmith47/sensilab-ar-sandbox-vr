// GardenPlant.shader
// The garden's flowers, seeds and sun. Opaque, vertex coloured, lit per vertex by the garden's sun (a point in
// the room, global _GardenSunPos, strength _GardenSunPos.w) plus a soft light from above, so moving the sun
// moves the light on the plants. Two-sided (leaves and petals are single sheets). _Unlit 1 draws the colour
// as is (the sun itself). Alpha is always 1, so the passthrough never shows through. Lives in Resources so it
// is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/GardenPlant"
{
	Properties
	{
		_Color("Tint", Color) = (1, 1, 1, 1)
		_Unlit("Unlit", Float) = 0
		_Ambient("Ambient", Range(0, 1)) = 0.45
	}
	SubShader
	{
		Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
		Cull Off

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile_instancing
			#include "UnityCG.cginc"

			float4 _GardenSunPos;   // xyz: world position, w: strength 0..1
			float4 _GardenUp;       // the tray's up
			float _Unlit;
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
				float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
				float3 n = normalize(UnityObjectToWorldNormal(v.normal));
				float4 c = v.color * UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
				if (_Unlit < 0.5)
				{
					float3 toSun = normalize(_GardenSunPos.xyz - world);
					float3 up = length(_GardenUp.xyz) > 0.5 ? normalize(_GardenUp.xyz) : float3(0, 1, 0);
					// Two-sided: a sheet is lit from whichever side faces the light, a little less from behind.
					float d = dot(n, toSun);
					float sun = d > 0 ? d : -d * 0.6;
					float sky = abs(dot(n, up)) * 0.5 + 0.5;
					float light = _Ambient * sky + (1 - _Ambient) * sun * _GardenSunPos.w;
					c.rgb *= light;
				}
				o.vertex = UnityObjectToClipPos(v.vertex);
				o.color = float4(c.rgb, 1);
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				return fixed4(i.color.rgb, 1);
			}
			ENDCG
		}
	}
}
