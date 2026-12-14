// 작은 화면에 그린 폭발 연기를 원래 화면에 합친다. 앞에 있는 천체의 테두리에서 번지지 않게 깊이가 비슷한 칸을 고른다.
Shader "SolarVoyage/BlastJoin"
{
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+8" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            TEXTURE2D(_SV_BlastTex); SAMPLER(sampler_SV_BlastTex);
            float4 _SV_BlastTex_TexelSize;
            struct V { float4 cs : SV_POSITION; float4 sp : TEXCOORD0; };
            V vert(uint id : SV_VertexID)
            {
                V o;
                o.cs = float4(id == 1 ? 3 : -1, id == 2 ? 3 : -1, 0.5, 1);
                o.sp = ComputeScreenPos(o.cs);
                return o;
            }
            float Eye(float2 uv) { float r = SampleSceneDepth(uv); return r > 0 ? LinearEyeDepth(r, _ZBufferParams) : 1e18; }
            float4 frag(V i) : SV_Target
            {
                float2 uv = i.sp.xy / i.sp.w;
                float2 size;
                _SV_BlastTex.GetDimensions(size.x, size.y);
                float2 g = uv * size - 0.5, f = frac(g);
                g = floor(g);
                float eye = Eye(uv), total = 0;
                float4 sum = 0;
                [unroll] for (int k = 0; k < 4; k++)
                {
                    float2 o = float2(k & 1, k >> 1);
                    float2 at = (g + o + 0.5) / size;
                    float e = Eye(at);
                    float w = (o.x > 0 ? f.x : 1 - f.x) * (o.y > 0 ? f.y : 1 - f.y) + 1e-3;
                    w *= max(1 - abs(e - eye) / max(min(e, eye), 1e-3) * 4, 0.002);
                    // 작은 화면의 점무늬가 보이지 않게 조금 넓게 읽는다
                    sum += SAMPLE_TEXTURE2D_LOD(_SV_BlastTex, sampler_SV_BlastTex, at + (f - 0.5) * 0.5 / size, 0) * w;
                    total += w;
                }
                return sum / total;
            }
            ENDHLSL
        }
    }
}
