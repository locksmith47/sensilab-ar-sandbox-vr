// AntOverlay.shader
// The ant colony's see-through layers (AntColonyRenderer), drawn over the sand: pass 0 is the water (a flat
// sheet at the water level, the sand above it hiding it, shaded with the ripples of AntColonyRipples), pass 1
// the scent trails (a mesh lying on the sand, coloured from the scent texture: R food trail, G alarm, B home
// trail), and pass 2 the ant hills (AntColonyNests: dirt, fading into the sand at the foot). Lives in Resources so it is included in builds.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/AntOverlay"
{
	Properties
	{
		_MainTex("Scent", 2D) = "black" {}
		_Color("Water", Color) = (0.15, 0.4, 0.7, 0.6)
		_Strength("Scent strength", Range(0, 4)) = 1.3
		_RippleTex("Ripples", 2D) = "black" {}
		_DirtTex("Dirt", 2D) = "white" {}
		_RippleSlope("Ripple slope", Range(0, 20)) = 6
	}

	CGINCLUDE
	#include "UnityCG.cginc"

	sampler2D _MainTex;
	float4 _Color;
	float _Strength;
	float4 _LightDir;
	sampler2D _RippleTex;
	float4 _RippleTexel;   // xy: one ripple cell in uv, z: in metres
	float _RippleSlope;
	// The ant nest cutaway's box (see SandSurface.shader): the water, trails and hills inside it are hidden.
	float4x4 _SandCutMatrix;
	void SandCut(float3 world)
	{
	#ifdef SANDBOX_CUT
		float3 q = mul(_SandCutMatrix, float4(world, 1)).xyz;
		if (abs(q.x) < 1 && q.z > 0 && q.z < 1) discard;
	#endif
	}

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
			#pragma multi_compile _ SANDBOX_CUT
			fixed4 fragWater(v2f i) : SV_Target
			{
				SandCut(i.world);
				// A slight glint towards the light, and less see-through at a glancing angle.
				float3 view = normalize(_WorldSpaceCameraPos - i.world);
				float3 toLight = length(_LightDir.xyz) > 0.5 ? normalize(_LightDir.xyz) : float3(0, 1, 0);
				// Ripples (AntColonyRipples): the surface normal from the height field's slope. The quad's uv covers
				// the pit, like the ripple grid. (Tray space, which is close enough to world for the light.)
				float2 t = _RippleTexel.xy;
				float dx = tex2D(_RippleTex, i.uv + float2(t.x, 0)).r - tex2D(_RippleTex, i.uv - float2(t.x, 0)).r;
				float dz = tex2D(_RippleTex, i.uv + float2(0, t.y)).r - tex2D(_RippleTex, i.uv - float2(0, t.y)).r;
				// (_RippleSlope was chosen for 3 mm cells.)
				float slope = _RippleSlope * 0.003 / max(_RippleTexel.z, 1e-4);
				float3 n = normalize(float3(-dx * slope, 1, -dz * slope));
				float spec = pow(saturate(dot(reflect(-toLight, n), view)), 40) * 0.6;
				float fres = pow(1 - saturate(dot(n, view)), 3);
				float a = saturate(_Color.a + fres * 0.35);
				// Crests catch the light, troughs are a little darker.
				float shade = 1 + (n.x * toLight.x + n.z * toLight.z) * 1.5;
				// And the sky caught on the faces turned towards the eye.
				float sky = saturate(dot(normalize(n.xz + 1e-5), normalize(view.xz + 1e-5)) * length(n.xz) * 2);
				return fixed4(_Color.rgb * shade + spec + sky * 0.25, saturate(a + sky * 0.2));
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
			#pragma multi_compile _ SANDBOX_CUT
			fixed4 fragScent(v2f i) : SV_Target
			{
				SandCut(i.world);
				float3 s = saturate(tex2D(_MainTex, i.uv).rgb * _Strength);
				// Food trail yellow-green, alarm violet (the colour of the panicking ants that lay it), home trail blue.
				float3 food = float3(0.95, 0.85, 0.1), alarm = float3(0.75, 0.2, 1.0), home = float3(0.25, 0.55, 1.0);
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

		// Ant hills. Vertex colour: the dirt's tint, and how far it has faded in from the sand around it.
		Pass
		{
			ZWrite On
			Cull Off
			Offset -1, -1
			Blend SrcAlpha OneMinusSrcAlpha
			CGPROGRAM
			#pragma vertex vertHill
			#pragma fragment fragHill
			#pragma multi_compile _ SANDBOX_CUT

			sampler2D _DirtTex;
			float4 _PitSize;

			struct hillIn
			{
				float4 vertex : POSITION;
				float3 normal : NORMAL;
				float4 color : COLOR;
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct hillOut
			{
				float4 vertex : SV_POSITION;
				float4 color : COLOR;
				float2 metres : TEXCOORD0;
				float3 world : TEXCOORD1;
				UNITY_VERTEX_OUTPUT_STEREO
			};

			hillOut vertHill(hillIn v)
			{
				hillOut o;
				UNITY_SETUP_INSTANCE_ID(v);
				UNITY_INITIALIZE_OUTPUT(hillOut, o);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
				o.vertex = UnityObjectToClipPos(v.vertex);
				o.metres = v.vertex.xz + _PitSize.xy * 0.5;
				o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
				float3 toLight = length(_LightDir.xyz) > 0.5 ? normalize(_LightDir.xyz) : float3(0, 1, 0);
				float lit = saturate(dot(normalize(UnityObjectToWorldNormal(v.normal)), toLight));
				o.color = float4(v.color.rgb * (0.45 + 0.65 * lit), v.color.a);
				return o;
			}

			fixed4 fragHill(hillOut i) : SV_Target
			{
				clip(i.color.a - 0.01);
				SandCut(i.world);
				// The ground's dirt (AntGround.shader), and a finer layer of it for grains.
				float3 dirt = tex2D(_DirtTex, i.metres / 0.22).rgb * 0.5 + tex2D(_DirtTex, i.metres / 0.06).rgb * 0.5;
				return fixed4(dirt * i.color.rgb, i.color.a);
			}
			ENDCG
		}
	}
}
