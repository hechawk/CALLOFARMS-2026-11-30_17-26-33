// A swirling disc with a bright, wobbling edge. For a flat quad; it's seen from both sides.
Shader "Game/Portal"
{
    Properties
    {
        [HDR] _Color ("Edge", Color) = (1.6, 0.4, 2.4, 1)
        _Deep ("Inside", Color) = (0.12, 0.02, 0.3, 1)
        _Inside ("How solid the inside is", Range(0, 1)) = 0.95
        _Arms ("Arms of the swirl", Float) = 4
        _Speed ("Speed", Float) = 1.6
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-20" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Cull Off
            ZWrite Off
            Offset -2, -2
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color, _Deep;
                half _Inside;
                float _Arms, _Speed;
            CBUFFER_END

            struct Varyings { float4 position : SV_POSITION; float2 at : TEXCOORD0; };

            Varyings vert(float4 position : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings o;
                o.position = TransformObjectToHClip(position.xyz);
                o.at = uv * 2 - 1;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float r = length(i.at), angle = atan2(i.at.y, i.at.x), time = _Time.y * _Speed;
                float rim = 0.88 + 0.03 * sin(angle * 5 + time * 2) + 0.02 * sin(angle * 9 - time * 3);
                float inside = 1 - smoothstep(rim - 0.02, rim, r);
                float swirl = 0.5 + 0.5 * sin(angle * _Arms + 9 * sqrt(r) + time * 3);
                float bands = 0.5 + 0.5 * sin(angle * _Arms * 2 - 14 * r + time * 4);
                float edge = exp(-abs(r - rim) * 22);
                half3 color = lerp(_Deep.rgb, _Color.rgb * 0.55, swirl * swirl * r + bands * 0.15 * r) + _Color.rgb * edge + _Color.rgb * exp(-r * 9) * 0.6;
                float alpha = max(inside * _Inside, edge) * (1 - smoothstep(0.97, 1, r));
                return half4(color, alpha * _Color.a);
            }
            ENDHLSL
        }
    }
}
