// Glowing edges that are drawn over everything, for players who are marked by a Scope
Shader "Game/See Through"
{
    Properties
    {
        [HDR] _Color ("Edges", Color) = (1, 0.35, 0.05, 1)
        _Fill ("Inside", Range(0, 1)) = 0.25
        _Power ("Edge sharpness", Range(0.5, 6)) = 1.8
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Drawn where (Always = also through walls)", Float) = 8
        _Offset ("Towards the camera, for when it's not drawn through walls", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+100" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            ZTest [_ZTest]
            Offset [_Offset], [_Offset]
            ZWrite Off
            Cull Back
            Blend SrcAlpha OneMinusSrcAlpha

            // Every spot only once, or the parts of a body behind each other would add up
            Stencil { Ref 64 ReadMask 64 WriteMask 64 Comp NotEqual Pass Replace }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Fill;
                half _Power;
            CBUFFER_END

            struct Attributes { float4 position : POSITION; float3 normal : NORMAL; };
            struct Varyings { float4 position : SV_POSITION; float3 normal : TEXCOORD0; float3 view : TEXCOORD1; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(i.position.xyz);
                o.position = TransformWorldToHClip(world);
                o.normal = TransformObjectToWorldNormal(i.normal);
                o.view = GetWorldSpaceViewDir(world);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half edge = pow(1 - saturate(dot(normalize(i.normal), normalize(i.view))), _Power);
                return half4(_Color.rgb, _Color.a * saturate(_Fill + edge));
            }
            ENDHLSL
        }
    }
}
