// The flare in front of a zombie's glowing eye: additive, drawn over everything (no depth test), so the skull's own brow
// never clips it. ZombieEyes decides when it shows (facing the camera, nothing in the way) and scales it to nothing otherwise.
Shader "HouseAlwaysWins/EyeFlare"
{
    Properties
    {
        _BaseMap ("Flare (alpha)", 2D) = "white" {}
        [HDR] _BaseColor ("Colour", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+20" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Blend SrcAlpha One
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _BaseMap;
            half4 _BaseColor;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                half a = tex2D(_BaseMap, i.uv).a;
                return half4(_BaseColor.rgb, a * _BaseColor.a);
            }
            ENDCG
        }
    }
}
