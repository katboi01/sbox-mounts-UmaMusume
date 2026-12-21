import sbox.surface.v1;

public struct Standard : ISurface
{
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, TwoSided] bool RenderBackfaces;
	bool Unlit;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;
	Texture2D RoughnessMap;
	Texture2D MetalnessMap;
	Texture2D OcclusionMap;
	Texture2D OpacityMap;
	[Srgb] Texture2D Emission;

	// Pick the channel of each texture that has the value.
	float4 RoughnessChannel;
	float4 MetalnessChannel;
	float4 OcclusionChannel;
	float4 OpacityChannel;

	float2 Tiling = 1;
	float3 Tint = 1;
	float3 EmissionTint;
	float RoughnessScale;
	float RoughnessOffset;
	float MetalnessScale;
	float OpacityScale = 1;
	float NormalStrength;
	float Lighten;
	float Desaturation;
	float AlphaTestReference = 0.3333;

	public void Evaluate( SurfaceInput<NoVaryings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * Tiling;
		float3 color = i.Sample( Color, uv ).rgb + Lighten;
		color = lerp( color, dot( color, float3( 0.3, 0.59, 0.11 ) ), Desaturation );
		o.Albedo = saturate( color * Tint ) * i.VertexTint.rgb;
		if ( NormalStrength != 0 ) o.Normal = i.ToWorld( ComputeNormalFromRGTexture( i.Sample( Normal, uv ).rg ) );

		float opacity = 1;
		if ( AlphaTest || Translucent || Additive ) opacity = saturate( dot( i.Sample( OpacityMap, uv ), OpacityChannel ) * OpacityScale );
		o.Opacity = i.VertexTint.a * opacity;
		o.AlphaTestReference = AlphaTestReference;

		o.Roughness = saturate( dot( i.Sample( RoughnessMap, uv ), RoughnessChannel ) * RoughnessScale + RoughnessOffset );
		o.Metalness = saturate( dot( i.Sample( MetalnessMap, uv ), MetalnessChannel ) * MetalnessScale );
		o.AmbientOcclusion = saturate( dot( i.Sample( OcclusionMap, uv ), OcclusionChannel ) );
		o.Emission = i.Sample( Emission, uv ).rgb * EmissionTint;
		o.Unlit = Unlit;
		o.Additive = Additive;
	}
}
