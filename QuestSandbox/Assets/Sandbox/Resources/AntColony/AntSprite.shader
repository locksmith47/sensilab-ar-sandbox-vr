// AntSprite.shader
// The ant colony's ants (AntColonyRenderer): the original sandbox's top-down ant sprites on quads lying on the
// sand, drawn instanced. Each instance has a rectangle of the texture (_UVRect: scale xy, offset zw, for the walk
// cycle sheet) and a tint (_Color, alpha fades dead ants out). Alpha tested, so they sort with the sand; lit
// gently from _LightDir by the quad's normal (which follows the slope under the ant). Lives in Resources so it is
// included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/AntSprite"
{
	Properties
	{
		_MainTex("Sprite", 2D) = "white" {}
		_Ambient("Ambient", Range(0, 1)) = 0.6
		_Cutoff("Cutoff", Range(0, 1)) = 0.5
	}

	SubShader
	{
		Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }

		Pass
		{
			Cull Off
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma multi_compile_instancing
			#include "UnityCG.cginc"

			sampler2D _MainTex;
			float4 _LightDir;
			float _Ambient;
			float _Cutoff;

			UNITY_INSTANCING_BUFFER_START(Props)
				UNITY_DEFINE_INSTANCED_PROP(float4, _UVRect)
				UNITY_DEFINE_INSTANCED_PROP(float4, _Color)
			UNITY_INSTANCING_BUFFER_END(Props)

			struct appdata
			{
				float4 vertex : POSITION;
				float3 normal : NORMAL;
				float2 uv : TEXCOORD0;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float2 uv : TEXCOORD0;
				float4 color : COLOR;
				UNITY_VERTEX_OUTPUT_STEREO
			};

			v2f vert(appdata v)
			{
				v2f o;
				UNITY_SETUP_INSTANCE_ID(v);
				UNITY_INITIALIZE_OUTPUT(v2f, o);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
				float4 rect = UNITY_ACCESS_INSTANCED_PROP(Props, _UVRect);
				float4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
				float3 n = normalize(UnityObjectToWorldNormal(v.normal));
				float3 toLight = length(_LightDir.xyz) > 0.5 ? normalize(_LightDir.xyz) : float3(0, 1, 0);
				float lit = saturate(abs(dot(n, toLight)));
				o.vertex = UnityObjectToClipPos(v.vertex);
				o.uv = v.uv * rect.xy + rect.zw;
				o.color = float4(tint.rgb * (_Ambient + (1 - _Ambient) * lit), tint.a);
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				fixed4 c = tex2D(_MainTex, i.uv);
				// Fading out: a dither-free fade by raising the cut-off.
				clip(c.a * i.color.a - _Cutoff);
				return fixed4(c.rgb * i.color.rgb, 1);
			}
			ENDCG
		}
	}
}
