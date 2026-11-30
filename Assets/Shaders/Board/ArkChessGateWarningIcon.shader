Shader "ArkChess/Board/GateWarningIcon"
{
    Properties
    {
        [HDR] _Color ("Icon Color", Color) = (0.35, 0.88, 1.0, 0.95)
        _OutlineWidth ("Triangle Line Width", Range(0.02, 0.12)) = 0.055
        _PulseSpeed ("Pulse Speed", Float) = 2.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+25"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "GateTriangleSDF"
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
                half4 _Color;
                float _OutlineWidth;
                float _PulseSpeed;
            CBUFFER_END

            // Equilateral triangle SDF centered at origin
            float sdEquilateralTriangle(float2 p, float r)
            {
                const float k = 1.7320508; // sqrt(3)
                p.x = abs(p.x) - r;
                p.y = p.y + r / k;
                if (p.x + k * p.y > 0.0)
                    p = float2(p.x - k * p.y, -k * p.x - p.y) * 0.5;
                p.x -= clamp(p.x, -2.0 * r, 0.0);
                return -length(p) * sign(p.y);
            }

            float sdBox(float2 p, float2 b)
            {
                float2 d = abs(p) - b;
                return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // Map UV [0,1] -> [-1,1]
                float2 p = (IN.uv - 0.5) * 2.0;
                p.y += 0.12;

                // Crisp hollow triangle outline
                float dTri = sdEquilateralTriangle(p, 0.72);
                float triStroke = 1.0 - smoothstep(_OutlineWidth * 0.65, _OutlineWidth, abs(dTri));
                float triFill = (1.0 - smoothstep(0.0, 0.02, dTri)) * 0.14;

                // Exclamation bar + dot inside triangle
                float dBar = sdBox(p - float2(0.0, 0.08), float2(0.065, 0.22));
                float dDot = length(p - float2(0.0, -0.26)) - 0.068;
                float exclMask = max(1.0 - smoothstep(0.0, 0.025, dBar), 1.0 - smoothstep(0.0, 0.025, dDot));

                float mask = saturate(triStroke + exclMask + triFill);
                if (mask < 0.01) discard;

                float pulse = 0.90 + 0.10 * sin(_Time.y * _PulseSpeed);
                return half4(_Color.rgb * pulse, mask * _Color.a);
            }
            ENDHLSL
        }
    }
}
