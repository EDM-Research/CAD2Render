// Converts a color image to one channel: linear luminance (Rec. 709 weights), optionally sRGB encoded.
// Used by ImageSaver.SaveLuminance (mono color export). The source is sampled as linear color.
Shader "Hidden/Cad2Render/Luminance"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _GammaEncode ("sRGB encode the result", Float) = 0
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _GammaEncode;

            float LinearToSrgb(float c)
            {
                c = saturate(c);
                return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(c, 1.0 / 2.4) - 0.055;
            }

            float4 frag(v2f_img i) : SV_Target
            {
                float3 rgb = tex2D(_MainTex, i.uv).rgb;
                float y = dot(rgb, float3(0.2126, 0.7152, 0.0722));
                if (_GammaEncode > 0.5)
                    y = LinearToSrgb(y);
                return float4(y, y, y, 1);
            }
            ENDCG
        }
    }
}
