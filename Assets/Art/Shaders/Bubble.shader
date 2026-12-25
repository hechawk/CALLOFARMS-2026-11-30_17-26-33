// A soap bubble: clear in the middle, bright at the rim, with slowly moving colours. Also visible from the inside.
Shader "Game/Bubble"
{
    Properties
    {
        [HDR] _Tint("Tint", Color) = (0.75, 0.9, 1, 1)
        _Film("Film, seen straight on", Range(0, 1)) = 0.13
        _Rim("Rim", Range(0, 1)) = 0.75
        _Wobble("Wobble", Range(0, 0.1)) = 0.025
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                half _Film, _Rim;
                float _Wobble;
            CBUFFER_END

            struct Varyings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float3 normal : TEXCOORD1; float3 local : TEXCOORD2; };

            Varyings Vert(float3 position : POSITION, float3 normal : NORMAL)
            {
                Varyings o;
                o.local = position * 2;   // the sphere is 1 across
                float wave = sin(o.local.y * 5 + _Time.y * 3) + sin(o.local.x * 4 - _Time.y * 2.3) + sin(o.local.z * 6 + _Time.y * 2.7);
                o.world = TransformObjectToWorld(position * (1 + wave * _Wobble * 0.5));
                o.normal = TransformObjectToWorldNormal(normal);
                o.clip = TransformWorldToHClip(o.world);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 view = normalize(GetWorldSpaceViewDir(i.world));
                float facing = abs(dot(normalize(i.normal), view));
                float rim = pow(1 - facing, 3);

                float swirl = sin(i.local.x * 3 + _Time.y * 0.7) + sin(i.local.y * 4 + sin(i.local.z * 3 + _Time.y)) + rim * 3;
                half3 film = 0.6 + 0.4 * cos(swirl * 2 + float3(0, 2.1, 4.2));   // rainbow bands
                float alpha = _Film * (0.6 + 0.4 * sin(swirl * 3)) + rim * _Rim;
                float shine = smoothstep(0.985, 0.998, dot(normalize(i.local), normalize(float3(-0.5, 0.75, -0.4))));   // window reflection
                return half4(film * _Tint.rgb + shine, saturate(alpha + shine * 0.8) * _Tint.a);
            }
            ENDHLSL
        }
    }
}
