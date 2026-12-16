// HEADER: Description = "Umamusume character, toon shaded by the scene lights";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

// The game multiplies its cheek blush over the face, white leaving it unchanged. Multiplying reads the colour
// already drawn, which not every render path has, so this alpha blends a colour that tints skin about the same.
Feature( F_BLUSH, 0..1, "Blush" );
// The game's eye: highlight layers on the second UV set.
Feature( F_EYE, 0..1, "Eye" );
// The game's two-tone toon shading: its painted shadow colour where the surface turns from the light.
Feature( F_TOON, 0..1, "Toon" );
FeatureRule( Allow1( F_BLUSH, F_EYE, F_TOON ), "One material type" );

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
StaticCombo( S_BLUSH, F_BLUSH, Sys( ALL ) );
StaticCombo( S_EYE, F_EYE, Sys( ALL ) );
StaticCombo( S_TOON, F_TOON, Sys( ALL ) );
#include "sbox/pixel.slangh"
#include "sbox/classes/light.slangh"
#include "sbox/classes/ambient_light.slangh"
#include "sbox/classes/fog.slangh"

#if S_BLUSH
	BoolAttribute( translucent, true );
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( DepthWriteEnable, false );
#endif

SamplerState g_sColor < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
float3 g_vColorTint < Default3( 1, 1, 1 ); >;

#if S_EYE
	CreateInputTexture2D( High0, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
	CreateInputTexture2D( High1, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tHigh0 < Channel( RGBA, Box( High0 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	Texture2D g_tHigh1 < Channel( RGBA, Box( High1 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	float g_flHigh0Strength < Default( 1 ); >;
	float g_flHigh1Strength < Default( 1 ); >;
	float g_flHighLimit < Default( 0.5 ); >;
#endif

#if S_TOON
	CreateInputTexture2D( ToonColor, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	CreateInputTexture2D( ShadowMask, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tToon < Channel( RGBA, Box( ToonColor ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	Texture2D g_tShadowMask < Channel( RGBA, Box( ShadowMask ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	float g_flToonStep < Default( 0.4 ); >;
	float g_flToonFeather < Default( 0.1 ); >;
#endif

// Light reaching a surface, split in two: where each light falls past the toon step (lit) and the rest (shade),
// which the game paints in its own shadow colour. Ambient light only ever shows the shadow colour.
struct ToonLight
{
	float3 Lit;
	float3 Shade;
};

ToonLight GatherLight( PixelInput i, float3 normal, float mask, float step, float feather )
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
		float facing = dot( normal, light.Direction );
		float3 color = light.Color * light.Attenuation;
		float lit = smoothstep( -feather * 0.5, feather * 0.5, facing * mask - step ) * light.Visibility;
		// Past the terminator a light still fills the shadow side a little, fading out as it turns fully away.
		result.Lit += color * lit;
		result.Shade += color * ( 1 - lit ) * saturate( facing * 0.5 + 0.5 );
	}
	return result;
}

float3 ApplyFog( PixelInput i, float3 color )
{
	if ( !g_bFogEnabled ) return color;
	return Fog::Apply( i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz, i.vPositionSs.xy, color );
}

// Projected decals (blood, bullet holes) over this spot. Each blends the colour under it either towards its own or by
// multiplying it, so together they scale and offset every channel: colour * Scale + Offset. Resolving them over black and
// over white finds both, which then apply to the lit colour and to the painted shadow colour alike.
struct DecalLayer
{
	float3 Scale;
	float3 Offset;
	float3 Normal;
};

DecalLayer GatherDecals( PixelInput i, float3 normal )
{
	DecalLayer layer;
	layer.Scale = 1;
	layer.Offset = 0;
	layer.Normal = normal;
	#if !S_MODE_DEPTH
		Material m = Material::Init( i.vPositionWithOffsetWs, i.vPositionSs );
		m.Normal = normal;
		m.GeometricNormal = normal;
		m.Albedo = 0;
		Decals::Apply( m.WorldPosition, m );
		layer.Offset = m.Albedo;
		layer.Normal = m.Normal;
		m.Albedo = 1;
		m.Normal = normal;
		Decals::Apply( m.WorldPosition, m );
		layer.Scale = m.Albedo - layer.Offset;
	#endif
	return layer;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uvMain = i.vTextureCoords.xy;
	float3 albedo = g_tColor.Sample( g_sColor, uvMain ).rgb * g_vColorTint;
	float3 normal = normalize( i.vNormalWs );
	// The blush is a translucent tint over the face, which takes the decals itself.
	DecalLayer decalLayer;
	decalLayer.Scale = 1;
	decalLayer.Offset = 0;
	decalLayer.Normal = normal;
	#if !S_BLUSH
		decalLayer = GatherDecals( i, normal );
	#endif
	albedo = albedo * decalLayer.Scale + decalLayer.Offset;
	normal = decalLayer.Normal;
	#if S_TOON
		// The mask's red channel biases each spot towards light or shadow, as in the game.
		float mask = g_tShadowMask.Sample( g_sColor, uvMain ).r;
		ToonLight light = GatherLight( i, normal, mask, g_flToonStep, max( g_flToonFeather, 0.02 ) );
		float3 shadow = g_tToon.Sample( g_sColor, uvMain ).rgb * g_vColorTint;
		shadow = shadow * decalLayer.Scale + decalLayer.Offset;
		return float4( ApplyFog( i, albedo * light.Lit + shadow * light.Shade ), 1 );
	#else
		// Eyes, brows and blush take the light softly, with no hard terminator across them.
		ToonLight light = GatherLight( i, normal, 1, -1, 1 );
		float3 total = light.Lit + light.Shade;
		float3 color = albedo;
		#if S_EYE
			float2 uv = i.vTextureCoords.zw;
			color += ( g_tHigh0.Sample( g_sColor, uv ).r * g_flHigh0Strength > g_flHighLimit ? 1.0 : 0.0 )
				+ ( g_tHigh1.Sample( g_sColor, uv ).r * g_flHigh1Strength > g_flHighLimit ? 1.0 : 0.0 );
			color = saturate( color );
		#endif
		#if S_BLUSH
			// Multiplying by color darkens each channel by up to 1 - min(color); blending that much of the colour that
			// remains once the white is taken out tints a light surface the same way.
			float opacity = 1 - min( color.r, min( color.g, color.b ) );
			if ( opacity < 0.002 ) discard;
			return float4( ApplyFog( i, saturate( ( color - ( 1 - opacity ) ) / opacity ) * total ), opacity );
		#endif
		return float4( ApplyFog( i, color * total ), 1 );
	#endif
}
#endif
