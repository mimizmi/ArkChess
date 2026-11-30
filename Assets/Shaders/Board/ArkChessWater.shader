Shader "ArkChess/Board/URPWater"
{
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.18, 0.58, 0.62, 0.62)
        _DeepColor    ("Deep Color",    Color) = (0.06, 0.25, 0.36, 0.84)
        _BumpMap      ("Normal Map", 2D) = "bump" {}
        _NormalTiling ("Normal Tiling", Float) = 0.562
        _BumpScale    ("Normal Strength", Range(0, 2)) = 0.55
        _Speed        ("Flow Speed", Float) = 0.35
        _CausticsColor("Caustics Tint", Color) = (0.65, 0.92, 0.95, 1)
        _CausticsStrength ("Caustics Strength", Range(0, 1)) = 0.32
        _SpecularPower("Specular Power", Range(8, 256)) = 64
        _SpecularIntensity ("Specular Intensity", Range(0, 2)) = 0.65
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "ForwardWater"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float2 uv          : TEXCOORD1;
            };

            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _CausticsColor;
                float4 _BumpMap_ST;
                float _NormalTiling;
                float _BumpScale;
                float _Speed;
                float _CausticsStrength;
                float _SpecularPower;
                float _SpecularIntensity;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float t = _Time.y * _Speed;
                float2 uv1 = IN.uv * _NormalTiling + float2(t * 0.25, t * 0.14);
                float2 uv2 = IN.uv * (_NormalTiling * 1.37) + float2(-t * 0.18, t * 0.22);

                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv1), _BumpScale);
                half3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv2), _BumpScale * 0.8);
                half3 normalTS = normalize(half3(n1.xy + n2.xy, n1.z * n2.z));

                // Board lies on XY plane with surface facing -Z
                half3 normalWS = normalize(half3(normalTS.x, normalTS.y, -abs(normalTS.z)));

                float3 viewDirWS = normalize(GetWorldSpaceViewDir(IN.positionWS));
                Light mainLight = GetMainLight();
                float3 lightDirWS = normalize(mainLight.direction);

                half fresnel = pow(saturate(1.0 - dot(normalWS, viewDirWS)), 2.5);
                half4 baseCol = lerp(_ShallowColor, _DeepColor, saturate(fresnel * 0.75 + 0.25));

                // Procedural shimmering caustics from dual normal interference
                half caustics = saturate(dot(n1.xy, n2.xy) * 2.5 + 0.2);
                caustics = pow(caustics, 3.0) * _CausticsStrength;

                // Blinn-Phong sun specular
                float3 halfVec = normalize(lightDirWS + viewDirWS);
                half spec = pow(saturate(dot(normalWS, halfVec)), _SpecularPower) * _SpecularIntensity;

                half3 finalRgb = baseCol.rgb + _CausticsColor.rgb * caustics + mainLight.color * spec;
                return half4(finalRgb, baseCol.a);
            }
            ENDHLSL
        }
    }
}
