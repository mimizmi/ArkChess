Shader "ArkChess/Board/GateHologram"
{
    Properties
    {
        [HDR] _EdgeColor ("Wireframe Edge Color", Color) = (0.28, 0.86, 1.0, 1.0)
        _FillColor ("Glass Interior Tint", Color) = (0.15, 0.65, 1.0, 0.14)
        _EdgeWidth ("Edge Thickness", Range(0.01, 0.12)) = 0.045
        _CornerBoost ("Corner Bracket Length", Range(0.15, 0.5)) = 0.30
        _PulseSpeed ("Pulse Speed", Float) = 1.8
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+20"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "GateWireframeCube"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _EdgeColor;
                half4 _FillColor;
                float _EdgeWidth;
                float _CornerBoost;
                float _PulseSpeed;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 d = min(IN.uv, 1.0 - IN.uv);
                float minD = min(d.x, d.y);
                float maxD = max(d.x, d.y);

                // Sharp wireframe border on all 12 cube edges
                float lineMask = 1.0 - smoothstep(_EdgeWidth * 0.45, _EdgeWidth, minD);

                // Stronger corner brackets (matching Arknights screenshot corner highlights)
                float nearCorner = 1.0 - smoothstep(_CornerBoost * 0.7, _CornerBoost, maxD);
                float edgeAlpha = lineMask * lerp(0.55, 1.0, nearCorner);

                float pulse = 0.92 + 0.08 * sin(_Time.y * _PulseSpeed);
                half3 rgb = lerp(_FillColor.rgb, _EdgeColor.rgb, saturate(edgeAlpha)) * pulse;
                half alpha = saturate(_FillColor.a + edgeAlpha * _EdgeColor.a);
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
