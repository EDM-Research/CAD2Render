Shader "Unlit/FalseColor"
{
    Properties
    {
		_FalseColor("False Color (raw value, a Vector so it is never color space converted)", Vector) = (0,0,0,1)
        _FalseColorTex ("False Color Texture", 2D) = "black" {}
        _useFalseColorTex("Use texture as false color", Float) = -1
        _renderOnTop("Renderd the object in front of others", Float) = -1
        _objectId("Current object being renderd", Float) = -1
        _FalseColorUV("UV set of the false color texture (0-3), should match the UV set of the material", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull off
        LOD 100

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 5.0

            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float2 uv1 : TEXCOORD1;
                float2 uv2 : TEXCOORD2;
                float2 uv3 : TEXCOORD3;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 screenPos : TEXCOORD2;
            };

            
            Texture2D _FalseColorTex;
            float4 _FalseColorTex_ST;
            SamplerState my_point_mirror_sampler;

            int _useFalseColorTex;
            float4 _FalseColor;
            int _objectId;
            int _currentObjectId;
            int _renderOnTop;
            float _FalseColorUV;

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);

                // unoccluded mask (texture array slice): only the current object is drawn (all vertices of the others in one point
                // outside the view), so nothing occludes it. It keeps its own depth: its front side must still hide its back side.
                if (_currentObjectId >= 0 && _objectId != _currentObjectId)
                    o.vertex = float4(2, 2, 2, 1);

                // on top: the depth (z / w) is squeezed into a thin layer at the near plane, in front of everything else.
                // Setting z alone is not enough: the depth is z / w, and w is the distance to the camera. The own depth is
                // kept inside the layer, so the on top objects still hide each other (and their own back sides) correctly.
                // UNITY_NEAR_CLIP_VALUE is the depth of the near plane: 1 with reversed z (DX12), -1 OpenGL, 0 otherwise.
                if (_renderOnTop > 0 && _currentObjectId < 0)
                {
                    const float onTopLayer = 0.001; // only geometry closer than 1.001 * near plane still lies in front
                    o.vertex.z = o.vertex.w * UNITY_NEAR_CLIP_VALUE * (1 - onTopLayer) + o.vertex.z * onTopLayer;
                }
                // objects without a FalseColor component (not exported, _renderOnTop = -1) keep their depth so they still
                // occlude the exported objects, they are drawn in the background color (_FalseColor default / black)

                // use the same UV set as the material (_UVBase / _UVBlendMask)
                float2 uv = v.uv;
                if (_FalseColorUV > 2.5)
                    uv = v.uv3;
                else if (_FalseColorUV > 1.5)
                    uv = v.uv2;
                else if (_FalseColorUV > 0.5)
                    uv = v.uv1;
                o.uv = TRANSFORM_TEX(uv, _FalseColorTex);
                o.screenPos = ComputeScreenPos(o.vertex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {

                fixed4 chosenColor;
                if (_useFalseColorTex > 0) {
                    // only the alpha (defect) comes from the texture: its rgb can be color space converted,
                    // the exporter needs the exact raw false color to find the object again
                    chosenColor = fixed4(_FalseColor.rgb, _FalseColorTex.Sample(my_point_mirror_sampler, i.uv).a);
                }
                else {
                    chosenColor = _FalseColor.rgba;
                }
                if (_currentObjectId < 0)
                    return chosenColor;

                if (_objectId == _currentObjectId) {
                    return fixed4(1.0f, 1.0f, 1.0f, chosenColor.a);
                }
                else
                    return fixed4(0.0f, 0.0f, 0.0f, 1.0f);
            }
            ENDCG
        }
    }
}
