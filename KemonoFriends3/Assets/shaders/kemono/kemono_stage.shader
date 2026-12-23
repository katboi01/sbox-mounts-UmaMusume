// HEADER: Description = "Kemono Friends 3 stages and furniture: the game's painted shade over the scene's light";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

// The shade the game painted, on the second UV set.
Feature( F_SHADOWMAP, 0..1, "Painted shade" );
// Skies and signs, shown as they are.
Feature( F_UNLIT, 0..1, "Unlit" );
// Blended by its alpha. Everything else is cut out where its alpha is under a half, as the game draws leaves and grass.
Feature( F_TRANSLUCENT, 0..1, "Translucent" );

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
StaticCombo( S_SHADOWMAP, F_SHADOWMAP, Sys( ALL ) );
StaticCombo( S_UNLIT, F_UNLIT, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#define S_ALPHA_TEST ( S_TRANSLUCENT == 0 )
#if S_TRANSLUCENT
	BoolAttribute( translucent, true );
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( DepthWriteEnable, false );
#endif
#include "sbox/pixel.slangh"
BoolAttribute( renderbackfaces, F_RENDER_BACKFACES != 0 );

SamplerState g_sColor < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
float4 g_vTint < Default4( 1, 1, 1, 1 ); >;

#if S_SHADOWMAP
	CreateInputTexture2D( Shadow, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tShadow < Channel( RGBA, Box( Shadow ), Srgb ); OutputFormat( DXT1 ); SrgbRead( true ); >;
#endif

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 color = g_tColor.Sample( g_sColor, i.vTextureCoords.xy ) * g_vTint;
	#if S_SHADOWMAP
		color.rgb *= g_tShadow.Sample( g_sColor, i.vTextureCoords.zw ).rgb;
	#endif
	#if S_ALPHA_TEST
		// Sharpen the edge around the cutoff so alpha to coverage antialiases it instead of fading it.
		color.a = saturate( ( color.a - 0.5 ) / max( fwidth( color.a ), 0.0001 ) + 0.5 );
		if ( color.a <= 0 ) discard;
	#endif
	#if S_MODE_DEPTH && S_TRANSLUCENT
		clip( color.a - 0.5 );
	#endif

	Material m = Material::Init();
	m.Albedo = color.rgb;
	m.Normal = normalize( i.vNormalWs.xyz );
	m.Roughness = 1;
	m.Metalness = 0;
	#if S_ALPHA_TEST
		m.Opacity = color.a;
	#endif
	#if S_UNLIT
		m.Emission = m.Albedo;
		m.Albedo = 0;
	#endif
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = i.vTextureCoords.xy;
	float4 result = ShadingModelStandard::Shade( i, m );
	#if S_TRANSLUCENT
		result.a = color.a;
	#endif
	return result;
}
#endif
