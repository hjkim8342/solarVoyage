// 궤도선 · 진행 방향 선. 정점 색의 알파로 흐리게.
Shader "SolarVoyage/Line"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+2" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct A { float4 p : POSITION; float4 c : COLOR; };
            struct V { float4 cs : SV_POSITION; float4 c : COLOR; };
            V vert(A a) { V o; o.cs = TransformObjectToHClip(a.p.xyz); o.c = a.c; return o; }
            float4 frag(V i) : SV_Target { return i.c; }
            ENDHLSL
        }
    }
}
