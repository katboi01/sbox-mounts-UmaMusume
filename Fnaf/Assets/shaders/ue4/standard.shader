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

	// Sheets with the pictures of an animation: columns and rows, how much of the sheet plays each second, and the part of a
	// picture that's shown.
	float2 Cells = 1;
	float SheetsPerSecond;
	float2 CellScale = 1;
	float2 CellOffset;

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

	/// A texture at a place that jumps between pictures, so the gradients have to come from the place before that.
	float4 Read( SurfaceInput<NoVaryings> i, MaterialTexture2D texture, float2 uv )
	{
		if ( Cells.x * Cells.y > 1 ) return i.SampleGrad( texture, uv, i.UvDdx * CellScale / Cells, i.UvDdy * CellScale / Cells );
		return i.Sample( texture, uv );
	}

	float2 PlaceInSheet( float2 uv, float time )
	{
		float count = Cells.x * Cells.y;
		float picture = min( floor( frac( time * SheetsPerSecond ) * count ), count - 1 );
		float2 cell = float2( fmod( picture, Cells.x ), floor( picture / Cells.x ) );
		// The edges stay out, as they blend with the next picture.
		return ( cell + clamp( frac( uv * CellScale + CellOffset ), 0.005, 0.995 ) ) / Cells;
	}

	public void Evaluate( SurfaceInput<NoVaryings> i, inout SurfaceOutput o )
	{
		float2 uv = Cells.x * Cells.y > 1 ? PlaceInSheet( i.Uv, i.Time ) : i.Uv * Tiling;
		float3 color = Read( i, Color, uv ).rgb + Lighten;
		color = lerp( color, dot( color, float3( 0.3, 0.59, 0.11 ) ), Desaturation );
		o.Albedo = saturate( color * Tint ) * i.VertexTint.rgb;
		if ( NormalStrength != 0 ) o.Normal = i.ToWorld( ComputeNormalFromRGTexture( Read( i, Normal, uv ).rg ) );

		float opacity = 1;
		if ( AlphaTest || Translucent || Additive ) opacity = saturate( dot( Read( i, OpacityMap, uv ), OpacityChannel ) * OpacityScale );
		o.Opacity = i.VertexTint.a * opacity;
		o.AlphaTestReference = AlphaTestReference;

		o.Roughness = saturate( dot( Read( i, RoughnessMap, uv ), RoughnessChannel ) * RoughnessScale + RoughnessOffset );
		o.Metalness = saturate( dot( Read( i, MetalnessMap, uv ), MetalnessChannel ) * MetalnessScale );
		o.AmbientOcclusion = saturate( dot( Read( i, OcclusionMap, uv ), OcclusionChannel ) );
		o.Emission = Read( i, Emission, uv ).rgb * EmissionTint;
		o.Unlit = Unlit;
		o.Additive = Additive;
	}
}
