// Wet paint in blotches over a player. It goes by the texture coordinates, so it moves along with the body.
Shader "Game/Paint Coat"
{
    Properties
    {
        _Color ("Paint", Color) = (1, 0.2, 0.6, 1)
        _Amount ("How much is covered", Range(0, 1)) = 0.5
        _Scale ("Blotches across the texture", Float) = 9
    }
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest+10" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Amount;
                float _Scale;
            CBUFFER_END

            struct Attributes { float4 position : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 position : SV_POSITION; float3 normal : TEXCOORD0; float3 view : TEXCOORD1; float2 uv : TEXCOORD2; };

            float2 Random2(float2 p)
            {
                p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
                return frac(sin(p) * 43758.5453);
            }

            // 1 in the middle of a blotch, 0 between them
            float Blotch(float2 uv)
            {
                float2 cell = floor(uv), inside = frac(uv);
                float best = 0;
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        float2 at = float2(x, y), r = Random2(cell + at);
                        best = max(best, (0.45 + 0.55 * r.x) * (1 - saturate(distance(at + r, inside))));
                    }
                return best;
            }

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(i.position.xyz);
                o.position = TransformWorldToHClip(world);
                o.normal = TransformObjectToWorldNormal(i.normal);
                o.view = GetWorldSpaceViewDir(world);
                o.uv = i.uv * _Scale;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float shape = Blotch(i.uv) + 0.25 * Blotch(i.uv * 3.1 + 7);
                clip(shape - lerp(1.05, 0.5, _Amount));
                float3 normal = normalize(i.normal);
                Light sun = GetMainLight();
                half3 light = sun.color * saturate(dot(normal, sun.direction)) + SampleSH(normal);
                half shine = pow(saturate(dot(normal, normalize(sun.direction + normalize(i.view)))), 60) * 0.5;
                return half4(_Color.rgb * light + shine, 1);
            }
            ENDHLSL
        }
    }
}
