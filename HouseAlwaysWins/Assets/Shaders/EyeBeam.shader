// The light rays from a zombie's eyes: a soft additive cone, brightest at the eye and fading out a short way in front
// of the head. Depth-tested (walls and the head itself hide it) but writes no depth. Its silhouette edges are faded, so
// the cone reads as a beam of light, not a solid shape. Used by ZombieEyes (material Resources/ZombieEyeBeam).
Shader "HouseAlwaysWins/EyeBeam"
{
    Properties
    {
        [HDR] _BaseColor ("Colour", Color) = (1, 0.5, 0.1, 0.5)
        _Falloff ("Fade along the beam", Range(0.5, 6)) = 2.2
        _Edge ("Soft edges", Range(0.5, 6)) = 1.6
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            half4 _BaseColor; half _Falloff, _Edge;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; float3 v : TEXCOORD2; float3 ax : TEXCOORD3; };

            v2f vert (appdata_base i)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(i.vertex);
                o.uv = i.texcoord.xy;
                o.n = UnityObjectToWorldNormal(i.normal);
                o.v = normalize(_WorldSpaceCameraPos - mul(unity_ObjectToWorld, i.vertex).xyz);
                o.ax = normalize(mul((float3x3)unity_ObjectToWorld, float3(0, 0, 1)));
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                half along = saturate(i.uv.y);                          // 0 at the eye, 1 at the far end
                half fade = pow(1.0 - along, _Falloff) * smoothstep(0.0, 0.12, along);     // no hard rim at the eye: the eyeball is the bright point
                half edge = pow(saturate(abs(dot(normalize(i.n), normalize(i.v)))), _Edge);
                // looking down the beam towards the eye (the zombie is looking at you): a bright glow round the eye instead
                half facing = pow(saturate(dot(normalize(i.ax), normalize(i.v))), 6.0) * pow(1.0 - along, 3.0);
                return half4(_BaseColor.rgb, _BaseColor.a * max(fade * edge, facing * 1.4));
            }
            ENDCG
        }
    }
}
