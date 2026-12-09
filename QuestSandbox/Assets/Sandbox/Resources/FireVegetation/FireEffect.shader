// FireEffect.shader
// Flames and smoke for the fire simulation (FireVegetation), drawn with DrawMeshInstancedIndirect on a unit quad
// (x -0.5..0.5, y 0..1). No textures: the flame's shape and flicker are made from the UVs and time.
//   Pass 0 "Flame": a billboard that turns about the tray's up to face the eye, premultiplied, mostly additive.
//   Pass 1 "Smoke": a puff that rises, grows and fades on a loop, drifting with the simulation's wind.
// Alpha only ever adds to the eye buffer's alpha, so passthrough doesn't leak through the sand behind an effect.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/FireEffect"
{
	Properties
	{
		_SmokeRise("Smoke rise (m)", Float) = 0.16
		_SmokeSpeed("Smoke loops per second", Float) = 0.35
		_SmokeAlpha("Smoke opacity", Float) = 0.45
	}
	CGINCLUDE
	#include "UnityCG.cginc"
	struct Instance
	{
		float3 Position;
		float Scale;
		float Rotation;
		float Burnt;
		float Fire;
		float Seed;
	};
	StructuredBuffer<Instance> Instances;
	float4x4 _SandboxToWorld;
	float4x4 _PlacementToWorld;
	float4 _Wind;   // xyz: drift over one smoke loop, world metres
	float _SmokeRise, _SmokeSpeed, _SmokeAlpha;

	struct appdata
	{
		float4 vertex : POSITION;
		float2 uv : TEXCOORD0;
	};
	struct v2f
	{
		float4 pos : SV_POSITION;
		float2 uv : TEXCOORD0;
		float4 data : TEXCOORD1;
	};
	ENDCG

	SubShader
	{
		Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
		Cull Off
		ZWrite Off
		ZTest LEqual

		Pass
		{
			Name "Flame"
			Blend One OneMinusSrcAlpha, One OneMinusSrcAlpha
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5

			v2f vert(appdata v, uint instanceID : SV_InstanceID)
			{
				Instance p = Instances[instanceID];
				float3 basePos = mul(_SandboxToWorld, float4(p.Position, 1.0)).xyz;
				float3 up = normalize(mul((float3x3)_PlacementToWorld, float3(0, 1, 0)));
				float trayScale = length(mul((float3x3)_PlacementToWorld, float3(0, 1, 0)));
				float3 toEye = _WorldSpaceCameraPos - basePos;
				float3 right = cross(up, toEye);
				right = dot(right, right) > 1e-8 ? normalize(right) : normalize(mul((float3x3)_PlacementToWorld, float3(1, 0, 0)));
				float flicker = 0.85 + 0.15 * sin(_Time.y * 11.0 + p.Seed * 37.0) * sin(_Time.y * 7.3 + p.Seed * 11.0);
				float height = p.Scale * trayScale * (0.35 + 0.65 * p.Fire) * flicker;
				float width = height * 0.6;
				float3 world = basePos + right * (v.vertex.x * width) + up * (v.vertex.y * height - height * 0.08);
				v2f o;
				o.pos = mul(UNITY_MATRIX_VP, float4(world, 1.0));
				o.uv = v.uv;
				o.data = float4(p.Seed, p.Fire, 0, 0);
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float t = _Time.y;
				float seed = i.data.x;
				float y = i.uv.y;
				float x = i.uv.x * 2.0 - 1.0;
				// Wavy, licking edges that rise up the flame.
				x += (sin(y * 7.0 - t * 9.0 + seed * 30.0) * 0.16 + sin(y * 15.0 - t * 14.0 + seed * 13.0) * 0.07) * y;
				float w = sqrt(saturate(y * 5.0)) * pow(saturate(1.0 - y), 0.7);
				float d = abs(x) / max(w, 1e-3);
				float shape = saturate(1.0 - d);
				shape = shape * shape * (3.0 - 2.0 * shape);
				float core = saturate(1.0 - d * 1.9) * saturate(1.1 - y * 1.3);
				float3 col = lerp(float3(0.95, 0.22, 0.02), float3(1.0, 0.72, 0.18), core) + core * core * float3(0.35, 0.3, 0.2);
				float a = shape * saturate(1.15 - y) * saturate(0.4 + i.data.y);
				return fixed4(col * a * 1.2, a * 0.65);
			}
			ENDCG
		}

		Pass
		{
			Name "Smoke"
			Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5

			v2f vert(appdata v, uint instanceID : SV_InstanceID)
			{
				Instance p = Instances[instanceID];
				float3 basePos = mul(_SandboxToWorld, float4(p.Position, 1.0)).xyz;
				float3 up = mul((float3x3)_PlacementToWorld, float3(0, 1, 0));
				float trayScale = length(up);
				float phase = frac(_Time.y * _SmokeSpeed * (0.8 + 0.4 * p.Seed) + p.Seed * 7.0);
				float3 centre = basePos + up * (0.01 + phase * _SmokeRise * (0.7 + 0.6 * p.Seed)) + _Wind.xyz * phase * phase;
				float size = p.Scale * trayScale * lerp(0.35, 1.6, phase);
				// Facing the eye: the view matrix's rows are the camera's right and up in world space.
				float3 camRight = UNITY_MATRIX_V[0].xyz;
				float3 camUp = UNITY_MATRIX_V[1].xyz;
				float3 world = centre + camRight * (v.vertex.x * size) + camUp * ((v.vertex.y - 0.5) * size);
				v2f o;
				o.pos = mul(UNITY_MATRIX_VP, float4(world, 1.0));
				o.uv = v.uv;
				float fade = sin(phase * 3.14159) * saturate(p.Fire * 1.5) * _SmokeAlpha;
				o.data = float4(p.Seed, fade, phase, 0);
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float2 c = i.uv * 2.0 - 1.0;
				// A lumpy, soft puff.
				float ang = atan2(c.y, c.x);
				float r = length(c) * (1.0 + 0.12 * sin(ang * 5.0 + i.data.x * 20.0 + i.data.z * 3.0));
				float a = saturate(1.0 - r);
				a = a * a * i.data.y;
				float3 col = lerp(float3(0.16, 0.15, 0.14), float3(0.42, 0.41, 0.4), i.data.z);
				return fixed4(col, a);
			}
			ENDCG
		}
	}
}
