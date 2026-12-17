// HEADER: Description = "Umamusume racecourse: lit by the scene's sun and sky, with the game's baked lightmap as occlusion";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

// The game's racecourse lightmap on the second UV set.
Feature( F_LIGHTMAP, 0..1, "Lightmap" );
// Leaves, crowds and railings cut out of their texture's alpha.
Feature( F_ALPHA_TEST, 0..1, "Alpha test" );
// Distant scenery cards, already painted with their light: shown as they are, not shaded again.
Feature( F_UNLIT, 0..1, "Unlit" );

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#define CUSTOM_MATERIAL_INPUTS
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );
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
StaticCombo( S_UNLIT, F_UNLIT, Sys( ALL ) );
#include "sbox/pixel.slangh"
// Cards (trees, crowds, railings) are seen from both sides.
BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );

SamplerState g_sColor < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
float3 g_vColorTint < Default3( 1, 1, 1 ); >;
float g_flAlphaCutoff < Default( 0.5 ); >;

#if S_LIGHTMAP
	SamplerState g_sLightmap < Filter( BILINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;
	CreateInputTexture2D( Lightmap, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tLightmap < Channel( RGBA, Box( Lightmap ), Srgb ); OutputFormat( DXT1 ); SrgbRead( true ); >;
	// How dark the lightmap's fully shaded spots leave the sky's light: the scene's sun adds its own shadows on top.
	float g_flLightmapFloor < Default( 0.35 ); >;
#endif

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 color = g_tColor.Sample( g_sColor, i.vTextureCoords.xy );
	#if S_ALPHA_TEST
		// Sharpen the edge around the cutoff so alpha to coverage antialiases it instead of fading it.
		color.a = saturate( ( color.a - g_flAlphaCutoff ) / max( fwidth( color.a ), 0.0001 ) + 0.5 );
		if ( color.a <= 0 ) discard;
	#endif

	Material m = Material::Init();
	m.Albedo = color.rgb * g_vColorTint;
	m.Normal = normalize( i.vNormalWs.xyz );
	m.Roughness = 1;
	m.Metalness = 0;
	#if S_ALPHA_TEST
		m.Opacity = color.a;
	#endif
	#if S_LIGHTMAP
		// The baked light says where the stands, trees and rails shade the course: it darkens the sky's ambient light
		// there, while the sun's shadows come from the scene's own light.
		float3 baked = g_tLightmap.Sample( g_sLightmap, i.vTextureCoords.zw ).rgb;
		m.AmbientOcclusion = lerp( g_flLightmapFloor, 1, saturate( dot( baked, float3( 0.3333, 0.3333, 0.3334 ) ) ) );
	#endif
	#if S_UNLIT
		m.Emission = m.Albedo;
		m.Albedo = 0;
	#endif
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = i.vTextureCoords.xy;
	return ShadingModelStandard::Shade( i, m );
}
#endif
