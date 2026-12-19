enum SplatShader {
    static let source = """
        #include <metal_stdlib>
        using namespace metal;
        struct Record {
            packed_float3 centre;
            packed_float3 scale;
            uchar4 colour;
            uchar4 quaternion;
        };
        struct Vertex {
            float4 position [[position]];
            float2 local;
            float4 colour;
        };
        vertex Vertex projectSplat(uint corner [[vertex_id]], uint instance [[instance_id]],
                                   device const Record *cloud [[buffer(0)]],
                                   device const uint *indices [[buffer(1)]],
                                   constant float4 *camera [[buffer(2)]]) {
            const float2 offsets[] = {float2(-1,-1),float2(1,-1),float2(-1,1),float2(1,1)};
            Record g = cloud[indices[instance]];
            float4 q = float4(g.quaternion)-128.0;
            q = dot(q,q)>0.0 ? normalize(q) : float4(1,0,0,0);
            // Inverse-rotate the two camera axes into the ellipsoid frame (WXYZ).
            float3 axis = -q.yzw;
            float3 right = camera[0].xyz, up = camera[1].xyz;
            float3 r = right+2*cross(axis,cross(axis,right)+q.x*right);
            float3 u = up+2*cross(axis,cross(axis,up)+q.x*up);
            float3 scale = float3(g.scale)*camera[2].w;
            r *= scale;
            u *= scale;
            // Square root of the projected 2x2 covariance, with a subpixel low-pass filter.
            float a = dot(r,r)+0.25, b = dot(r,u), c = dot(u,u)+0.25;
            float determinant = sqrt(max(0.0,a*c-b*b));
            float2x2 basis = float2x2(float2(a+determinant,b),float2(b,c+determinant))
                             *rsqrt(a+c+2*determinant);
            float3 relative = float3(g.centre)-camera[2].xyz;
            float2 centre = float2(dot(relative,right),dot(relative,up))*camera[2].w;
            float2 local = offsets[corner]*3;
            float2 pixel = centre + basis*local;
            Vertex v;
            v.position = float4(pixel*camera[3].xy+camera[3].zw,0,1);
            v.local = local;
            v.colour = float4(g.colour)/255.0;
            return v;
        }
        fragment float4 shadeSplat(Vertex v [[stage_in]]) {
            float d2 = dot(v.local,v.local);
            if (d2>9.0) discard_fragment();
            return float4(v.colour.rgb, v.colour.a*exp(-0.5*d2));
        }
        """
}
