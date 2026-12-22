using UnrealEngine4.Formats;
using BlendMode = UnrealEngine4.Formats.BlendMode;

namespace UnrealEngine4;

internal sealed class MaterialLoader( string package, int export ) : ResourceLoader<GameMount>
{
	protected override object Load() => Create( Host, Path, Read() );

	internal static Material Create( GameMount host, string path, MaterialData data )
	{
		var look = new MaterialLook( data, host.Library );
		var material = Material.Create( path, "shaders/ue4/standard.shader" );
		bool isAdditive = data.Blend == BlendMode.Additive;
		material.SetFeature( "F_ALPHA_TEST", data.Blend == BlendMode.Masked ? 1 : 0 );
		material.SetFeature( "F_TRANSLUCENT", data.Blend is BlendMode.Translucent or BlendMode.Modulate ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE", isAdditive ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", data.IsTwoSided ? 1 : 0 );
		material.Set( "g_bUnlit", data.Shading == "MSM_Unlit" );
		material.Set( "g_flAlphaTestReference", data.OpacityClip );

		material.Set( "g_tColor", CreateEye( host, path, data ) ?? host.LoadTexture( look.Color ) ?? Texture.White );
		material.Set( "g_vTint", ToVector( look.Tint ) );
		material.Set( "g_vTiling", look.Tiling );
		material.Set( "g_vCells", look.Cells );
		material.Set( "g_flSheetsPerSecond", look.SheetsPerSecond );
		material.Set( "g_vCellScale", look.CellScale );
		material.Set( "g_vCellOffset", look.CellOffset );
		material.Set( "g_flLighten", look.Lighten );
		material.Set( "g_flDesaturation", look.Desaturation );
		material.Set( "g_tEmission", host.LoadTexture( look.Emission ) ?? Texture.White );
		material.Set( "g_vEmissionTint", ToVector( look.EmissionTint ) );
		if ( host.LoadTexture( look.Normal ) is { } normal )
		{
			material.Set( "g_tNormal", normal );
			material.Set( "g_flNormalStrength", 1f );
		}

		SetChannel( host, material, "Roughness", look.Roughness );
		SetChannel( host, material, "Metalness", look.Metalness );
		SetChannel( host, material, "Occlusion", look.Occlusion );
		SetChannel( host, material, "Opacity", OpacityOf( look ) );
		material.Set( "g_flRoughnessScale", look.RoughnessScale );
		material.Set( "g_flRoughnessOffset", look.RoughnessOffset );
		material.Set( "g_flMetalnessScale", look.MetalnessScale );
		material.Set( "g_flOpacityScale", look.OpacityScale );
		return material;
	}

	/// <summary>The textures that the material uses.</summary>
	internal IEnumerable<ObjectRef> Textures() => Textures( Host, Read() );

	internal static IEnumerable<ObjectRef> Textures( GameMount host, MaterialData data )
	{
		var look = new MaterialLook( data, host.Library );
		return [look.Color, look.Normal, look.Emission, look.Roughness.Texture, look.Metalness.Texture, look.Occlusion.Texture, look.Opacity.Texture];
	}

	internal MaterialData Read()
	{
		var source = Host.Library.Open( package );
		return MaterialData.Read( Host.Library, source.Reference( export + 1 ) );
	}

	/// <summary>Returns null if the material isn't for decals, or if there's nothing to see.</summary>
	internal DecalDefinition CreateDecal()
	{
		var data = Read();
		if ( data.Domain != "MD_DeferredDecal" ) return null;
		var look = new MaterialLook( data, Host.Library );
		if ( Host.LoadTexture( look.Color ) is not { } color ) return null;
		var opacity = OpacityOf( look );
		if ( opacity != new MaterialLook.Channel( look.Color, 3 ) && Host.LoadTexture( opacity.Texture ) is { } mask ) color = Combine( color, mask, opacity.Index );
		return new()
		{
			ColorTexture = color,
			NormalTexture = Host.LoadTexture( look.Normal ),
			Tint = look.Tint.WithAlpha( Math.Min( look.OpacityScale, 1 ) ),
			Width = 1,
			Height = 1,
			EmbeddedResource = new() { ResourceCompiler = "embed" }
		};
	}

	/// <summary>Decals only have opacity in the alpha channel of their color.</summary>
	Texture Combine( Texture color, Texture mask, int channel )
	{
		Color32[] pixels = color.GetPixels(), opacity = mask.GetPixels();
		var result = new byte[pixels.Length * 4];
		for ( int y = 0; y < color.Height; y++ )
			for ( int x = 0; x < color.Width; x++ )
			{
				int i = y * color.Width + x;
				var other = opacity[y * mask.Height / color.Height * mask.Width + x * mask.Width / color.Width];
				(result[i * 4], result[i * 4 + 1], result[i * 4 + 2]) = (pixels[i].r, pixels[i].g, pixels[i].b);
				result[i * 4 + 3] = channel switch { 0 => other.r, 1 => other.g, 2 => other.b, _ => other.a };
			}
		return Texture.Create( color.Width, color.Height ).WithName( $"{Path}/decal" ).WithData( result ).WithMips().Finish();
	}

	/// <summary>
	/// Unreal's material for eyes shows the picture of an iris in a circle, and another one around it. Returns null for others.
	/// </summary>
	static Texture CreateEye( GameMount host, string path, MaterialData data )
	{
		if ( data.Shading != "MSM_Eye" || Picture( "IrisColor" ) is not { } iris || Picture( "ScleraColor" ) is not { } white ) return null;
		const int size = 512;
		float radius = Number( "Iris UV Radius", 0.15f ), scale = Number( "ScaleByCenter", 1 ), edge = Math.Max( Number( "LimbusUVWidthColor", 0.035f ), 0.005f );
		float pupil = Math.Max( Number( "PupilScale", 1 ), 0.1f );
		float irisLight = Number( "IrisBrightness", 1 ), whiteLight = Number( "ScleraBrightness", 1 );
		if ( radius <= 0 || scale <= 0 ) return null;
		Color32[] irisPixels = iris.GetPixels(), whitePixels = white.GetPixels();
		var result = new byte[size * size * 4];
		for ( int y = 0; y < size; y++ )
			for ( int x = 0; x < size; x++ )
			{
				var offset = (new Vector2( x + 0.5f, y + 0.5f ) / size - 0.5f) / scale;
				float distance = offset.Length;
				// The size of the pupil changes without moving the edge of the iris.
				float inside = Math.Min( distance / radius, 1 );
				float narrow = MathX.Lerp( 1 / pupil, 1, inside );
				var inner = Sample( irisPixels, iris, offset / (2 * radius) * narrow + 0.5f, irisLight );
				var outer = Sample( whitePixels, white, offset + 0.5f, whiteLight );
				float blend = Math.Clamp( (distance - radius + edge) / edge, 0, 1 );
				var color = Color.Lerp( inner, outer, blend * blend * (3 - 2 * blend) ).ToColor32();
				int i = (y * size + x) * 4;
				(result[i], result[i + 1], result[i + 2], result[i + 3]) = (color.r, color.g, color.b, 255);
			}
		return Texture.Create( size, size ).WithName( $"{path}/eye" ).WithData( result ).WithMips().Finish();

		float Number( string name, float other ) => data.Scalars.TryGetValue( name, out float value ) ? value : other;
		Texture Picture( string name ) => host.LoadTexture( data.Textures.FirstOrDefault( t => t.Name == name ).Texture );
	}

	/// <summary>Light is what the color is multiplied by, before it's made brighter for screens.</summary>
	static Color Sample( Color32[] pixels, Texture texture, Vector2 position, float light )
	{
		int x = Math.Clamp( (int)(position.x * texture.Width), 0, texture.Width - 1 ), y = Math.Clamp( (int)(position.y * texture.Height), 0, texture.Height - 1 );
		return (pixels[y * texture.Width + x].ToColor() * MathF.Pow( light, 1 / 2.2f )).WithAlpha( 1 );
	}

	/// <summary>Materials without a texture for it have their opacity in the alpha channel of their color.</summary>
	internal static MaterialLook.Channel OpacityOf( MaterialLook look ) => look.Opacity.IsNull ? new( look.Color, 3 ) : look.Opacity;

	static void SetChannel( GameMount host, Material material, string name, MaterialLook.Channel channel )
	{
		var texture = host.LoadTexture( channel.Texture );
		material.Set( $"g_t{name}Map", texture ?? Texture.White );
		var mask = Vector4.Zero;
		mask[texture is null ? 0 : channel.Index] = 1;
		material.Set( $"g_v{name}Channel", mask );
	}

	static Vector3 ToVector( Color color ) => new( color.r, color.g, color.b );
}
