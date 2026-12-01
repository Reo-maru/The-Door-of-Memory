Shader "UI/AnimeRawImage"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Intensity ("Intensity", Range(0, 1)) = 1
        _ColorSteps ("Color Steps", Range(2, 16)) = 7
        _Saturation ("Saturation", Range(0, 2)) = 1.35
        _Contrast ("Contrast", Range(0, 2)) = 1.15
        _Brightness ("Brightness", Range(-0.5, 0.5)) = 0.05
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM

            #pragma vertex vert
            #pragma fragment frag

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;

            float _Intensity;
            float _ColorSteps;
            float _Saturation;
            float _Contrast;
            float _Brightness;

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex   : SV_POSITION;
                fixed4 color    : COLOR;
                float2 uv       : TEXCOORD0;
            };

            v2f vert(appdata_t v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                o.color = v.color;
                return o;
            }

            float3 AdjustSaturation(float3 color, float saturation)
            {
                float gray = dot(color, float3(0.299, 0.587, 0.114));
                return lerp(float3(gray, gray, gray), color, saturation);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 original = tex2D(_MainTex, i.uv) * i.color;

                float3 col = original.rgb;

                col += _Brightness;
                col = (col - 0.5) * _Contrast + 0.5;
                col = AdjustSaturation(col, _Saturation);
                col = floor(col * _ColorSteps) / _ColorSteps;
                col = saturate(col);

                float3 finalCol = lerp(original.rgb, col, _Intensity);

                return fixed4(finalCol, original.a);
            }

            ENDCG
        }
    }
}