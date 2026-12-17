// The icon layers' depth (PeacekeeperIcons.RenderLayers): each pixel's distance from the camera, 0 at the near plane and 1
// at the far one, packed into red (coarse) and green (fine) so an 8-bit PNG keeps it to 1/65025. The client lays the
// fitted attachments' layers over each other by it. Editor only: used through Camera.RenderWithShader, never shipped.
Shader "Hidden/PeacekeeperIconDepth"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float _PeacekeeperIconNear;
            float _PeacekeeperIconFar;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float depth : TEXCOORD0;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.depth = -UnityObjectToViewPos(v.vertex).z;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float d = saturate((i.depth - _PeacekeeperIconNear) / (_PeacekeeperIconFar - _PeacekeeperIconNear)) * 0.9999;
                float coarse = floor(d * 255.0) / 255.0;
                float fine = frac(d * 255.0);
                return float4(coarse, fine, 0, 1);
            }
            ENDCG
        }
    }
}
