// HEADER: Description = "Kemono Friends 3 character, toon shaded by the scene lights";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

// 0: plain, softly shaded.
// 1: a Friend: her texture where she faces the light, and that times a shade colour where she turns from it.
// 2: an eyeball: its texture, glowing where that is clear.
// 3: a Cellien: clear glass from the front and opaque from the side, with an opaque core its vertex colours mark.
// 4: the line around everything: a larger copy of the mesh, inside out.
// 5: blended by its texture's alpha, such as a blush.
// One choice rather than a switch for each, so that only these are compiled and not every mix of them.
Feature( F_KIND, 0..5 ( 0="Plain", 1="Toon", 2="Eye", 3="Cellien", 4="Outline", 5="Translucent" ), "Kind" );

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
StaticCombo( S_KIND, F_KIND, Sys( ALL ) );
#define S_TOON ( S_KIND == 1 )
#define S_EYE ( S_KIND == 2 )
#define S_CELLIEN ( S_KIND == 3 )
#define S_OUTLINE ( S_KIND == 4 )
#define S_TRANSLUCENT ( S_KIND == 5 )
#if S_TRANSLUCENT || S_CELLIEN
	BoolAttribute( translucent, true );
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
	#if S_TRANSLUCENT
		RenderState( DepthWriteEnable, false );
	#endif
#endif
#include "sbox/pixel.slangh"
#include "sbox/classes/light.slangh"
#include "sbox/classes/ambient_light.slangh"
#include "sbox/classes/fog.slangh"

SamplerState g_sColor < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

#if S_TOON
	float4 g_vShadeColor < Default4( 1, 1, 1, 1 ); >;
	float g_flToonStep < Default( 0.42 ); >;
#endif
#if S_EYE
	float4 g_vEyeColor < Default4( 0, 0, 0, 1 ); >;
#endif
#if S_CELLIEN
	float g_flTranslucency < Default( 3 ); >;
#endif
#if S_OUTLINE
	float4 g_vOutlineColor < Default4( 0, 0, 0, 1 ); >;
#endif

// Light reaching a surface, split in two: that past the toon step, and the rest, which only shows the shade colour.
struct ToonLight
{
	float3 Lit;
	float3 Shade;
};

ToonLight GatherLight( PixelInput i, float3 normal, float step, float feather )
{
	float3 position = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	ToonLight result;
	result.Lit = 0;
	result.Shade = AmbientLight::From( position, i.vPositionSs, normal );
	uint count = Light::CountAll( i.vPositionSs );
	for ( uint k = 0; k < count; k++ )
	{
		Light light = Light::From( position, i.vPositionSs, k );
		if ( !light.LightData.IsDiffuseEnabled() ) continue;
		float facing = dot( normal, light.Direction ) * 0.5 + 0.5;
		float3 color = light.Color * light.Attenuation;
		float lit = saturate( ( facing - step ) / feather + 0.5 ) * light.Visibility;
		result.Lit += color * lit;
		// Past the step a light still fills the shaded side a little, fading out as it turns fully away.
		result.Shade += color * ( 1 - lit ) * saturate( facing );
	}
	// The game's textures are painted nearly white and shown about as bright as they are, so a strong sun would burn
	// them out. Light eases off past what shows them that way.
	float3 total = result.Lit + result.Shade;
	float bright = max( total.r, max( total.g, total.b ) );
	const float knee = 0.6, room = 0.5;
	if ( bright > knee )
	{
		float scale = ( knee + room * ( 1 - exp( ( knee - bright ) / room ) ) ) / bright;
		result.Lit *= scale;
		result.Shade *= scale;
	}
	return result;
}

float3 ApplyFog( PixelInput i, float3 color )
{
	if ( !g_bFogEnabled ) return color;
	return Fog::Apply( i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz, i.vPositionSs.xy, color );
}

// Projected decals (blood, bullet holes) over this spot, as a scale and an offset for the colour under them: resolving
// them over black and over white finds both.
void GatherDecals( PixelInput i, float3 normal, out float3 scale, out float3 offset )
{
	scale = 1;
	offset = 0;
	#if !S_MODE_DEPTH
		Material m = Material::Init( i.vPositionWithOffsetWs, i.vPositionSs );
		m.Normal = normal;
		m.GeometricNormal = normal;
		m.Albedo = 0;
		Decals::Apply( m.WorldPosition, m );
		offset = m.Albedo;
		m.Albedo = 1;
		m.Normal = normal;
		Decals::Apply( m.WorldPosition, m );
		scale = m.Albedo - offset;
	#endif
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 texel = g_tColor.Sample( g_sColor, i.vTextureCoords.xy );
	float3 albedo = texel.rgb;
	float3 normal = normalize( i.vNormalWs );
	float opacity = 1;

	#if S_OUTLINE
		// As bright as its surroundings, with no light side or dark side.
		ToonLight around = GatherLight( i, -normal, 0.5, 1 );
		ToonLight front = GatherLight( i, normal, 0.5, 1 );
		float3 light = max( around.Lit + around.Shade, front.Lit + front.Shade );
		return float4( ApplyFog( i, g_vOutlineColor.rgb * light ), 1 );
	#else
		#if S_EYE
			albedo += ( 1 - texel.a ) * g_vEyeColor.rgb;
		#endif
		#if S_TRANSLUCENT
			opacity = texel.a;
		#endif
		#if S_CELLIEN
			float3 toCamera = CalculatePositionToCameraDirWs( i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz );
			float edge = 1 - saturate( pow( saturate( dot( normal, toCamera ) ), g_flTranslucency ) );
			opacity = saturate( ( 1 - i.vTextureCoords.z ) * texel.a + edge );
		#endif
		#if S_MODE_DEPTH && ( S_TRANSLUCENT || S_CELLIEN )
			clip( opacity - 0.5 );
		#endif

		float3 decalScale, decalOffset;
		GatherDecals( i, normal, decalScale, decalOffset );
		#if S_TOON
			ToonLight light = GatherLight( i, normal, g_flToonStep, 0.02 );
			float3 shade = albedo * g_vShadeColor.rgb;
			float3 color = ( albedo * decalScale + decalOffset ) * light.Lit + ( shade * decalScale + decalOffset ) * light.Shade;
		#else
			// No hard edge between light and shade.
			ToonLight light = GatherLight( i, normal, 0.5, 1 );
			float3 color = ( albedo * decalScale + decalOffset ) * ( light.Lit + light.Shade );
		#endif
		return float4( ApplyFog( i, color ), opacity );
	#endif
}
#endif
