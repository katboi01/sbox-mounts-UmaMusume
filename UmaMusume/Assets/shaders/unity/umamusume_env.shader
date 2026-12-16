// HEADER: Description = "Umamusume racecourse: baked lighting, as the game draws its environments";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

// The game's racecourse lightmap on the second UV set, blending each spot from a shadow colour to a lit one.
Feature( F_LIGHTMAP, 0..1, "Lightmap" );
// Leaves, crowds and railings cut out of their texture's alpha.
Feature( F_ALPHA_TEST, 0..1, "Alpha test" );

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#define CUSTOM_MATERIAL_INPUTS
#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#define S_UV2 1
#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_LIGHTMAP, F_LIGHTMAP, Sys( ALL ) );
StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
#include "sbox/pixel.slangh"
#include "sbox/classes/fog.slangh"

#if S_ALPHA_TEST
	// Cards: seen from both sides.
	RenderState( CullMode, NONE );
	RenderState( AlphaToCoverageEnable, true );
#else
	RenderState( CullMode, BACK );
#endif

SamplerState g_sColor < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
float3 g_vColorTint < Default3( 1, 1, 1 ); >;
float g_flAlphaCutoff < Default( 0.5 ); >;

#if S_LIGHTMAP
	SamplerState g_sLightmap < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;
	CreateInputTexture2D( Lightmap, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLightmap < Channel( RGBA, Box( Lightmap ), Srgb ); OutputFormat( DXT1 ); SrgbRead( true ); >;
	float3 g_vLitColor < Default3( 1, 1, 1 ); >;
	float3 g_vShadowColor < Default3( 0.05, 0.06, 0.09 ); >;
#endif

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 color = g_tColor.Sample( g_sColor, i.vTextureCoords.xy );
	#if S_ALPHA_TEST
		// Sharpen the edge around the cutoff so alpha to coverage antialiases it instead of fading it.
		color.a = saturate( ( color.a - g_flAlphaCutoff ) / max( fwidth( color.a ), 0.0001 ) + 0.5 );
		if ( color.a <= 0 ) discard;
	#endif
	#if S_MODE_DEPTH
		return float4( 0, 0, 0, color.a );
	#endif

	float3 albedo = color.rgb * g_vColorTint;
	#if S_LIGHTMAP
		float3 baked = g_tLightmap.Sample( g_sLightmap, i.vTextureCoords.zw ).rgb;
		albedo *= lerp( g_vShadowColor, g_vLitColor, baked );
	#endif

	float3 position = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	if ( g_bFogEnabled ) albedo = Fog::Apply( position, i.vPositionSs.xy, albedo );
	#if S_ALPHA_TEST
		return float4( albedo, color.a );
	#else
		return float4( albedo, 1 );
	#endif
}
#endif
