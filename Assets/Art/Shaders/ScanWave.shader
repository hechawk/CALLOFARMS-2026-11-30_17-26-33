// A thin glowing ring on every surface at a certain distance from the middle. For a sphere around it. Needs the depth texture.
Shader "Game/Scan Wave"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (0.2, 1.4, 1.8, 1)
        _Edge ("Width of the front", Float) = 0.12
        _Trail ("Length of the trail", Float) = 2.5
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+50" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Cull Front
            ZTest Always
            ZWrite Off
            Blend SrcAlpha One

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Edge, _Trail, _Strength;
                float4 _Middle;   // w = radius
            CBUFFER_END

            float4 vert(float4 position : POSITION) : SV_POSITION { return TransformObjectToHClip(position.xyz); }

            half4 frag(float4 position : SV_POSITION) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(position);
                float depth = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
                #endif
                float behind = _Middle.w - distance(ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP), _Middle.xyz);
                float front = 1 - smoothstep(0, _Edge, abs(behind));
                float trail = behind > 0 ? 0.35 * saturate(1 - behind / _Trail) : 0;
                return half4(_Color.rgb, saturate(front + trail) * _Strength * _Color.a);
            }
            ENDHLSL
        }
    }
}
