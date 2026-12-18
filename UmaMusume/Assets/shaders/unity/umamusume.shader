// HEADER: Description = "Umamusume character, toon shaded by the scene lights";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

// The game's eye: highlight layers on the second UV set.
Feature( F_EYE, 0..1, "Eye" );
// The game's two-tone toon shading: its painted shadow colour where the surface turns from the light.
Feature( F_TOON, 0..1, "Toon" );
FeatureRule( Allow1( F_EYE, F_TOON ), "One material type" );
// The game's see-through parts (its "Alpha" materials: veils, ribbons, lace): blended by the shadow mask's blue channel.
Feature( F_TRANSLUCENT, 0..1, "Translucent" );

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
StaticCombo( S_EYE, F_EYE, Sys( ALL ) );
StaticCombo( S_TOON, F_TOON, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#if S_TRANSLUCENT
	BoolAttribute( translucent, true );
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( DepthWriteEnable, false );
#endif
#include "sbox/pixel.slangh"
#include "sbox/classes/light.slangh"
#include "sbox/classes/ambient_light.slangh"
#include "sbox/classes/fog.slangh"

SamplerState g_sColor < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
float3 g_vColorTint < Default3( 1, 1, 1 ); >;
// Toon surfaces are cut away where the shadow mask's blue channel (the game's opacity) falls below this.
float g_flCutoff < Default( 0 ); >;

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
	// The option mask's green channel is where the env map shows, its blue how strong the rim is (0.5 without one).
	CreateInputTexture2D( OptionMask, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0, 0, 0.5, 0 ) );
	CreateInputTexture2D( EnvMap, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
	Texture2D g_tOptionMask < Channel( RGBA, Box( OptionMask ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	Texture2D g_tEnv < Channel( RGBA, Box( EnvMap ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
	float g_flEnvRate < Default( 0 ); >;
	float g_flEnvBias < Default( 1 ); >;
	// A sheen on the parts that face the viewer, where the triple mask's green channel allows it.
	float3 g_vSpecularColor < Default3( 1, 1, 1 ); >;
	float g_flSpecularPower < Default( 0 ); >;
	// A light along the silhouette, brighter on the side the light falls on.
	float4 g_vRimColor < Default4( 1, 1, 1, 0.3922 ); >;
	float g_flRimStep < Default( 0.5 ); >;
	float g_flRimFeather < Default( 0.3 ); >;
	float g_flRimSpecRate < Default( 0 ); >;
	float g_flRimShadow < Default( 0 ); >;
	// The muddy skin. The game's dirt texture holds three levels of mud, one per channel, each shown by its rate; mud
	// takes the place of the colour, in its own lit and shaded tones.
	CreateInputTexture2D( Dirt, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tDirt < Channel( RGBA, Box( Dirt ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
	float3 g_vDirtRate < Default3( 0, 0, 0 ); >;
	float3 g_vDirtColor < Default3( 0.16, 0.1, 0.05 ); >;
	float3 g_vDirtToonColor < Default3( 0.08, 0.05, 0.025 ); >;
#endif

// Light reaching a surface, split in two: where each light falls past the toon step (lit) and the rest (shade),
// which the game paints in its own shadow colour. Ambient light only ever shows the shadow colour.
struct ToonLight
{
	float3 Lit;
	float3 Shade;
	// The direct light that reaches the spot, which the sheen takes, and that light weighted by how squarely it falls
	// plus the rim's own share of it, which the rim takes.
	float3 Total;
	float3 Rim;
};

// The game's terminator: half-Lambert facing times the mask, lit past the step, shaded by the step less the feather.
ToonLight GatherLight( PixelInput i, float3 normal, float mask, float step, float feather, float rimShadow = 0 )
{
	float3 position = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
	ToonLight result;
	result.Lit = 0;
	result.Shade = AmbientLight::From( position, i.vPositionSs, normal );
	// The game scales its sheen and rim by its main light alone.
	result.Total = 0;
	result.Rim = 0;
	uint count = Light::CountAll( i.vPositionSs );
	for ( uint k = 0; k < count; k++ )
	{
		Light light = Light::From( position, i.vPositionSs, k );
		if ( !light.LightData.IsDiffuseEnabled() ) continue;
		float facing = dot( normal, light.Direction );
		float3 color = light.Color * light.Attenuation;
		float lit = saturate( 1 - ( step - ( facing * 0.5 + 0.5 ) * mask ) / feather ) * light.Visibility;
		result.Total += color * light.Visibility;
		result.Rim += color * light.Visibility * ( saturate( facing ) + rimShadow );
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
	float4 texel = g_tColor.Sample( g_sColor, uvMain );
	float3 albedo = texel.rgb * g_vColorTint;
	float opacity = 1;
	#if S_TOON
		// The game's colour textures have no alpha: its opacity is the shadow mask's blue channel.
		float4 masks = g_tShadowMask.Sample( g_sColor, uvMain );
		clip( masks.b - g_flCutoff );
		#if S_TRANSLUCENT
			// Rising from nothing at the cutoff to full at white, so a part fades out where it ends.
			opacity = saturate( ( masks.b - g_flCutoff ) / max( 1 - g_flCutoff, 0.001 ) ) * texel.a;
			// Shadows and depth take only the parts that are mostly there.
			#if S_MODE_DEPTH
				clip( opacity - 0.5 );
			#endif
		#endif
	#endif
	float3 normal = normalize( i.vNormalWs );
	DecalLayer decalLayer = GatherDecals( i, normal );
	albedo = albedo * decalLayer.Scale + decalLayer.Offset;
	normal = decalLayer.Normal;
	#if S_TOON
		// The mask's red channel biases each spot towards light or shadow, as in the game.
		float mask = masks.r;
		ToonLight light = GatherLight( i, normal, mask, g_flToonStep, max( g_flToonFeather, 0.02 ), g_flRimShadow );
		float3 shadow = g_tToon.Sample( g_sColor, uvMain ).rgb * g_vColorTint;
		float dirt = saturate( dot( g_tDirt.Sample( g_sColor, uvMain ).rgb, g_vDirtRate ) );
		albedo = lerp( albedo, g_vDirtColor, dirt );
		shadow = lerp( shadow, g_vDirtToonColor, dirt );
		shadow = shadow * decalLayer.Scale + decalLayer.Offset;
		float3 color = albedo * light.Lit + shadow * light.Shade;

		float3 toCamera = CalculatePositionToCameraDirWs( i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz );
		float facingCamera = dot( normal, toCamera );
		float4 option = g_tOptionMask.Sample( g_sColor, uvMain );
		color += masks.g * pow( saturate( facingCamera ), g_flSpecularPower * 10 + 1 ) * g_vSpecularColor * light.Total;

		// The env map is a sphere map, looked up by the normal as the camera sees it.
		float3 forward = g_vCameraDirWs;
		float3 right = normalize( cross( forward, abs( forward.z ) > 0.99 ? float3( 1, 0, 0 ) : float3( 0, 0, 1 ) ) );
		float3 up = cross( right, forward );
		float2 uvEnv = float2( dot( normal, right ), dot( normal, up ) ) * 0.5 + 0.5;
		float3 env = g_tEnv.Sample( g_sColor, uvEnv ).rgb;
		color = lerp( color, color * env * g_flEnvBias, option.g * g_flEnvRate );

		float rim = saturate( ( g_flRimStep - facingCamera ) / max( g_flRimFeather, 0.0001 ) );
		rim *= rim;
		rim *= rim * g_vRimColor.a * option.b;
		color += lerp( g_vSpecularColor, g_vRimColor.rgb, g_flRimSpecRate ) * rim * light.Rim;
		return float4( ApplyFog( i, color ), opacity );
	#else
		// Eyes and brows take the light softly, with no hard terminator across them.
		ToonLight light = GatherLight( i, normal, 1, 0.5, 1 );
		float3 total = light.Lit + light.Shade;
		float3 color = albedo;
		#if S_EYE
			float2 uv = i.vTextureCoords.zw;
			color += ( g_tHigh0.Sample( g_sColor, uv ).r * g_flHigh0Strength > g_flHighLimit ? 1.0 : 0.0 )
				+ ( g_tHigh1.Sample( g_sColor, uv ).r * g_flHigh1Strength > g_flHighLimit ? 1.0 : 0.0 );
			color = saturate( color );
		#endif
		return float4( ApplyFog( i, color * total ), opacity );
	#endif
}
#endif
