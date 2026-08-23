Shader "FastUI/TMP SDF"
{
	Properties
	{
		_MainTex("Font Atlas", 2D) = "white" {}
		[HDR]_FaceColor("Face Color", Color) = (1,1,1,1)
		_FaceDilate("Face Dilate", Range(-1,1)) = 0
		[HDR]_OutlineColor("Outline Color", Color) = (0,0,0,1)
		_OutlineWidth("Outline Thickness", Range(0,1)) = 0
		_OutlineSoftness("Outline Softness", Range(0,1)) = 0
		_StencilComp("Stencil Comparison", Float) = 8
		_Stencil("Stencil ID", Float) = 0
		_StencilOp("Stencil Operation", Float) = 0
		_StencilWriteMask("Stencil Write Mask", Float) = 255
		_StencilReadMask("Stencil Read Mask", Float) = 255
		_ColorMask("Color Mask", Float) = 15
		_UseUIAlphaClip("Use Alpha Clip", Float) = 0
	}
	SubShader
	{
		Tags
		{
			"Queue"="Transparent"
			"IgnoreProjector"="True"
			"RenderType"="Transparent"
		}
		Stencil
		{
			Ref [_Stencil]
			Comp [_StencilComp]
			Pass [_StencilOp]
			ReadMask [_StencilReadMask]
			WriteMask [_StencilWriteMask]
		}
		Cull Off
		Lighting Off
		ZWrite Off
		ZTest Always
		Blend SrcAlpha OneMinusSrcAlpha
		ColorMask [_ColorMask]
		Pass
		{
			CGPROGRAM
			#pragma target 3.0
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"
			struct appdata
			{
				float4 vertex : POSITION;
				fixed4 color : COLOR;
				float2 uv : TEXCOORD0;
			};
			struct v2f
			{
				float4 vertex : SV_POSITION;
				fixed4 color : COLOR;
				float2 uv : TEXCOORD0;
			};
			sampler2D _MainTex;
			fixed4 _FaceColor;
			fixed4 _OutlineColor;
			float _FaceDilate;
			float _OutlineWidth;
			float _OutlineSoftness;
			float _UseUIAlphaClip;
			v2f vert(appdata input)
			{
				v2f output;
				output.vertex = UnityObjectToClipPos(input.vertex);
				output.color = input.color;
				output.uv = input.uv;
				return output;
			}
			fixed4 frag(v2f input) : SV_Target
			{
				float distanceValue = tex2D(_MainTex, input.uv).a;
				float threshold = 0.5 - _FaceDilate * 0.5;
				float edge = max(fwidth(distanceValue) * (1.0 + _OutlineSoftness * 4.0), 0.0001);
				float faceAlpha = smoothstep(threshold - edge, threshold + edge, distanceValue);
				float outlineThreshold = threshold - _OutlineWidth * 0.5;
				float outlineAlpha = smoothstep(outlineThreshold - edge, outlineThreshold + edge, distanceValue);
				fixed4 face = _FaceColor * input.color;
				float outlineOnly = saturate(outlineAlpha - faceAlpha);
				fixed4 result;
				result.rgb = face.rgb * faceAlpha + _OutlineColor.rgb * outlineOnly;
				result.a = face.a * faceAlpha + _OutlineColor.a * outlineOnly;
				if (_UseUIAlphaClip > 0.5)
				{
					clip(result.a - 0.001);
				}
				return result;
			}
			ENDCG
		}
	}
}
