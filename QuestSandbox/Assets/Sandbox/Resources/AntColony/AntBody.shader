// AntBody.shader
// The ant colony's 3D things (AntColonyRenderer): spiders, grasshoppers, berries, food piles, nests and the bits
// of food ants carry, all low-poly meshes built in code and drawn instanced. Vertex coloured, flat lit from
// _LightDir (towards the light) plus ambient, both faces drawn. A vertex with alpha 1 is tinted by the instance's
// _Color (rgb); _Color.a is unused here. Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/AntBody"
{
	Properties
	{
		_Ambient("Ambient", Range(0, 1)) = 0.5
		[HideInInspector] _IgnoreCut("Ignore the cutaway", Float) = 0
	}

	SubShader
	{
		Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }

		Pass
		{
			Cull Off
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile_instancing
			#pragma multi_compile _ SANDBOX_CUT
			// One matrix an instance instead of two. (Legs are stretched, but only along their length, which their
			// normals are square to.)
			#pragma instancing_options assumeuniformscaling
			#include "UnityCG.cginc"

			float4 _LightDir;
			float _Ambient;
			// The ant nest cutaway's box (see SandSurface.shader): things inside it are hidden, except on a material
			// with _IgnoreCut (the ants the cutaway shows in the tunnels).
			float4x4 _SandCutMatrix;
			float _IgnoreCut;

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
				float3 world : TEXCOORD0;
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
				float lit = d > 0 ? d : -d * 0.6;
				o.vertex = UnityObjectToClipPos(v.vertex);
				o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
				o.color = float4(rgb * (_Ambient + (1 - _Ambient) * lit), 1);
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
			#ifdef SANDBOX_CUT
				float3 q = mul(_SandCutMatrix, float4(i.world, 1)).xyz;
				if (_IgnoreCut < 0.5 && abs(q.x) < 1 && q.z > 0 && q.z < 1) discard;
			#endif
				return fixed4(i.color.rgb, 1);
			}
			ENDCG
		}
	}
}
