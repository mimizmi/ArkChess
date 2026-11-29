Shader "SpineDots/URP/Skeleton"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("Main Texture", 2D) = "white" {}
        [Toggle(_STRAIGHT_ALPHA_INPUT)] _StraightAlphaInput ("Straight Alpha Texture", Float) = 1
        _InstanceTint ("Instance Tint", Color) = (1, 1, 1, 1)
        _InstanceOverlay ("Instance Overlay", Color) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Cull Off
        ZWrite Off
        Blend One OneMinusSrcAlpha

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _STRAIGHT_ALPHA_INPUT
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(half4, _InstanceTint)
                UNITY_DEFINE_INSTANCED_PROP(half4, _InstanceOverlay)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float3 positionOS : POSITION;
                half4 color       : COLOR;
                float2 uv         : TEXCOORD0;
                half4 overlay     : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color       : COLOR;
                float2 uv         : TEXCOORD0;
                half4 overlay     : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.positionCS = TransformObjectToHClip(IN.positionOS);
                OUT.color = IN.color;
                OUT.uv = IN.uv;
                OUT.overlay = IN.overlay;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);

                #if defined(_STRAIGHT_ALPHA_INPUT)
                    tex.rgb *= tex.a;
                #endif

                half4 instTint = UNITY_ACCESS_INSTANCED_PROP(Props, _InstanceTint);
                half4 instOverlay = UNITY_ACCESS_INSTANCED_PROP(Props, _InstanceOverlay);

                half4 tint = IN.color * instTint;

                // Premultiplied alpha tinting
                half4 col;
                col.a = tex.a * tint.a;
                col.rgb = tex.rgb * tint.rgb * tint.a;

                // Per-entity overlay / hit-flash (supports both Tier 1 vertex overlay and Tier 2 instanced overlay)
                half4 ov = IN.overlay.a >= instOverlay.a ? IN.overlay : instOverlay;
                col.rgb = lerp(col.rgb, ov.rgb * col.a, ov.a);

                return col;
            }
            ENDHLSL
        }
    }
}
