// SlimeGround.shader
// The whole sand surface while slime mode runs (Scripts/Slime): dark ground lit by the room's key light, white
// contour lines when contours are showing, and the slime's trails on it, each species its own colour. A species
// that glows isn't shaded, brightens at the core of its veins, and lights the sand around it. One opaque pass in
// place of the map, its shading and the sand (SandboxVRCamera.ModeDrawsGround), so it costs less than they do,
// and alpha is 1 so the passthrough never shows through. The panel's view of the sand uses it too.
//
// This file is part of sensilab-ar-sandbox (GPL-3.0-or-later).

Shader "Hidden/Sandbox/SlimeGround"
{
	Properties
	{
		_HeightTex("Height Texture", 2D) = "white" {}
		_LabelMaskTex("Label Mask Texture", 2D) = "white" {}
		_ContourStride("Contour Stride (mm)", float) = 20
		_ContourWidth("Contour Width", float) = 1
		_MinorContours("Minor Contours", float) = 0
		_MinDepth("Min Depth (mm)", float) = 1000
		_MaxDepth("Max Depth (mm)", float) = 2000
	}
	SubShader
	{
		Tags { "RenderType"="Opaque" "Queue"="Geometry" }
		Cull Off

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#pragma target 4.5
			#include "UnityCG.cginc"

			struct v2f
			{
				float4 vertex : SV_POSITION;
				float2 uv_HeightTex : TEXCOORD0;
				float2 uv_LabelMaskTex : TEXCOORD1;
				float depthMM : TEXCOORD2;
				float2 pit : TEXCOORD3;      // 0..1 over the pit, as the sim's grid
				float light : TEXCOORD4;
			};

			#include "../../Shaders/SandboxShaderHelper.cginc"

			sampler2D _SlimeTrail, _SlimeTrailBefore, _SlimeGlow, _SlimeGlowBefore;
			float4 _SlimeColours[4];     // linear rgb, a = glows
			float _SlimeBlend;           // how far from the step before to the latest
			float _SlimeGain;
			float _SlimeContours;        // strength of the contour lines, 0 = off
			float4 _SlimeGround;         // the ground's colour (linear)
			float4x4 _SlimeToTray;       // sandbox space -> tray space (up = +y)
			float4 _SlimeLight;          // towards the light, tray space

			float3 TrayPos(uint i) { return mul(_SlimeToTray, float4(VertexBuffer[i], 1)).xyz; }

			v2f vert(uint id : SV_VertexID)
			{
				uint vi = GetVertexID(id);
				uint count, stride;
				VertexBuffer.GetDimensions(count, stride);
				uint w = (uint)MeshWidth, h = count / w;
				uint x = vi % w, y = vi / w;
				float3 n = cross(TrayPos(y + 1 < h ? vi + w : vi) - TrayPos(y > 0 ? vi - w : vi),
				                 TrayPos(x + 1 < w ? vi + 1 : vi) - TrayPos(x > 0 ? vi - 1 : vi));
				n = normalize((n.y < 0 ? -n : n) + float3(0, 1e-9, 0));

				v2f o;
				o.vertex = mul(UNITY_MATRIX_VP, mul(Mat_Object2World, float4(VertexBuffer[vi], 1.0f)));
				o.uv_HeightTex = TRANSFORM_TEX(UVBuffer[vi], _HeightTex);
				o.uv_LabelMaskTex = TRANSFORM_TEX(UVBuffer[vi], _LabelMaskTex);
				o.depthMM = _MeshZScale > 0 ? VertexBuffer[vi].z / _MeshZScale : 0;
				o.pit = float2(x, y) / float2(w - 1, h - 1);
				o.light = 0.3 + 0.7 * saturate(dot(n, normalize(_SlimeLight.xyz)));
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float3 colour = _SlimeGround.rgb * i.light;

				// White contour lines, with gaps for the labels.
				float major, minor;
				ScreenSpaceContourCoverage(i.depthMM, major, minor);
				float2 label = tex2D(_LabelMaskTex, i.uv_LabelMaskTex).rg;
				float lines = (label.r == 1 || label.g != 0) ? label.g : max(major * 0.75, minor * 0.16);
				colour = lerp(colour, float3(1, 1, 1), lines * _SlimeContours);

				// The light glowing slime throws on the sand around it.
				float4 glows = float4(_SlimeColours[0].a, _SlimeColours[1].a, _SlimeColours[2].a, _SlimeColours[3].a);
				float4 halo = lerp(tex2D(_SlimeGlowBefore, i.pit), tex2D(_SlimeGlow, i.pit), _SlimeBlend) * glows;
				float4 haloShare = halo / max(dot(halo, 1), 1e-4);
				halo *= haloShare;   // where several overlap, the strongest shows rather than their sum
				colour += 0.5 * (halo.x * _SlimeColours[0].rgb + halo.y * _SlimeColours[1].rgb
				                + halo.z * _SlimeColours[2].rgb + halo.w * _SlimeColours[3].rgb);

				// The slime itself.
				float4 t = max(lerp(tex2D(_SlimeTrailBefore, i.pit), tex2D(_SlimeTrail, i.pit), _SlimeBlend), 0);
				float total = dot(t, 1);
				float4 share = t / max(total, 1e-4);
				float cover = 1 - exp(-total * _SlimeGain);
				// The strongest species takes most of the colour, so where they cross stays a colour and not white.
				float4 strong = share * share * share;
				float most = max(max(share.x, share.y), max(share.z, share.w));
				share = strong / max(dot(strong, 1), 1e-4);
				float3 slime = share.x * _SlimeColours[0].rgb + share.y * _SlimeColours[1].rgb
				             + share.z * _SlimeColours[2].rgb + share.w * _SlimeColours[3].rgb;
				float glow = dot(share, glows);
				float core = saturate((total * most - 4) / 16) * saturate(most * 2 - 0.9);
				float3 plain = slime * (0.25 + 0.4 * i.light) * lerp(0.6, 1, cover);
				float3 bright = lerp(slime, float3(1, 1, 1), core * 0.45);
				colour = lerp(colour, lerp(plain, bright, glow), cover);
				return fixed4(colour, 1);
			}
			ENDCG
		}
	}
}
