// FirePlant.shader
// The fire simulation's trees, shrubs and grass (FireVegetation), drawn with DrawMeshInstancedIndirect from the
// instances FireVegetation.compute places. Low-poly, flat colours, one directional light, no textures. As a
// plant burns (Burnt 0 -> 1) its foliage blackens and shrinks; while burning or hot it glows orange.
// Mesh colour alpha marks foliage (1) vs trunk (0); uv.y is height up the plant (0 base, 1 top).
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/FirePlant"
{
	Properties
	{
		_Foliage("Foliage colour", Color) = (0.15, 0.35, 0.12, 1)
		_Trunk("Trunk colour", Color) = (0.33, 0.22, 0.12, 1)
		_Charred("Burnt colour", Color) = (0.05, 0.045, 0.04, 1)
		_BurntRadial("Burnt foliage width", Float) = 0.3
		_BurntHeight("Burnt foliage height", Float) = 1
		_Sway("Sway (m)", Float) = 0.002
		_Cull("Cull", Float) = 2
	}
	SubShader
	{
		Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
		Cull [_Cull]
		ZWrite On
		ZTest LEqual

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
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
			float4 _LightDir;
			float4 _Foliage, _Trunk, _Charred;
			float _BurntRadial, _BurntHeight, _Sway, _Cull;

			struct appdata
			{
				float4 vertex : POSITION;
				float3 normal : NORMAL;
				float4 color : COLOR;
				float2 uv : TEXCOORD0;
			};
			struct v2f
			{
				float4 pos : SV_POSITION;
				float3 colour : TEXCOORD0;
				float3 glow : TEXCOORD1;
				float3 normal : TEXCOORD2;
			};

			v2f vert(appdata v, uint instanceID : SV_InstanceID)
			{
				Instance p = Instances[instanceID];
				float foliage = v.color.a;
				float burnt = p.Burnt * foliage;
				float3 lp = v.vertex.xyz;
				lp.xz *= lerp(1.0, _BurntRadial, burnt);
				lp.y *= lerp(1.0, _BurntHeight, burnt);
				float s, c;
				sincos(p.Rotation, s, c);
				lp = float3(c * lp.x - s * lp.z, lp.y, s * lp.x + c * lp.z) * p.Scale;
				float3 n = v.normal;
				n = float3(c * n.x - s * n.z, n.y, s * n.x + c * n.z);
				// A little breeze in the tops of living plants.
				float sway = sin(_Time.y * 1.7 + p.Seed * 40.0) * _Sway * v.uv.y * v.uv.y * (1.0 - p.Burnt);
				lp.x += sway;

				float3 basePos = mul(_SandboxToWorld, float4(p.Position, 1.0)).xyz;
				float3 world = basePos + mul((float3x3)_PlacementToWorld, lp);

				v2f o;
				o.pos = mul(UNITY_MATRIX_VP, float4(world, 1.0));
				o.normal = normalize(mul((float3x3)_PlacementToWorld, n));
				float3 alive = foliage > 0.5 ? _Foliage.rgb * (0.8 + 0.4 * p.Seed) : _Trunk.rgb;
				o.colour = lerp(alive, _Charred.rgb, saturate(p.Burnt * (foliage > 0.5 ? 1.3 : 1.0)));
				// Burning or hot plants glow, most at the base where the embers are.
				float glow = p.Fire * (0.35 + 0.65 * (1.0 - v.uv.y)) * (0.75 + 0.25 * sin(_Time.y * 9.0 + p.Seed * 30.0));
				o.glow = float3(1.0, 0.32, 0.05) * glow;
				return o;
			}

			fixed4 frag(v2f i, fixed facing : VFACE) : SV_Target
			{
				float3 n = normalize(i.normal) * (_Cull < 0.5 && facing < 0 ? -1.0 : 1.0);
				float lambert = saturate(dot(n, _LightDir.xyz) * 0.6 + 0.4);
				float3 col = i.colour * (0.45 + 0.75 * lambert) + i.glow;
				return fixed4(col, 1.0);
			}
			ENDCG
		}
	}
}
