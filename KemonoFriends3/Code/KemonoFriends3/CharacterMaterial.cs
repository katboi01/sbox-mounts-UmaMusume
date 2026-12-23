using N = System.Numerics;

namespace KemonoUnity.KemonoFriends3;

/// <summary>Which of the game's shaders a material is drawn with.</summary>
internal enum MaterialKind
{
	/// <summary>A Friend: two tones, the second where she turns from the light.</summary>
	Toon,
	/// <summary>An eyeball, which shows its texture as it is with a glow where it is clear.</summary>
	Eye,
	/// <summary>The blush on the cheeks.</summary>
	Cheek,
	/// <summary>A Cellien: see-through where it faces the viewer.</summary>
	Cellien,
	/// <summary>A stage or a piece of furniture: its texture times the shade the game painted.</summary>
	Stage,
	/// <summary>A texture and nothing else.</summary>
	Unlit,
}

/// <summary>A material as the game's own shader of its kind draws it, or the line round it.</summary>
internal sealed class CharacterMaterial( CharacterAssembler.MaterialRef source, MaterialKind kind, bool outline = false ) : ResourceLoader<GameMount>
{
	/// <summary>Kept, as a material doesn't hold on to its textures.</summary>
	readonly List<Texture> textures = [];

	public bool Is( CharacterAssembler.MaterialRef other, MaterialKind otherKind ) => source.Self == other.Self && kind == otherKind;

	/// <summary>Told by what only that shader's materials have, as the shader's own name is deep inside of it.</summary>
	/// <param name="part">The game object that is drawn with it.</param>
	public static MaterialKind KindOf( CharacterAssembler.MaterialRef material, string part = "" )
	{
		if ( material.Textures.ContainsKey( "_Matcap" ) || material.Floats.ContainsKey( "_TranspArea" ) ) return MaterialKind.Cellien;
		if ( material.Floats.GetValueOrDefault( "_Is_Cheek" ) > 0 || part == "md_cheek" ) return MaterialKind.Cheek;
		if ( part is "md_eye_l" or "md_eye_r" ) return MaterialKind.Eye;
		if ( material.Textures.ContainsKey( "_1st_ShadeMap" ) ) return MaterialKind.Toon;
		return material.Tiling.ContainsKey( "_ShadowTex" ) ? MaterialKind.Stage : MaterialKind.Unlit;
	}

	Texture Load( string slot )
	{
		if ( !source.Textures.TryGetValue( slot, out var asset ) || TextureLoader.Load( Host.Data, asset ) is not { } texture ) return null;
		textures.Add( texture );
		return texture;
	}

	protected override object Load()
	{
		textures.Clear();
		bool scenery = kind is MaterialKind.Stage or MaterialKind.Unlit;
		var material = Material.Create( Path, scenery ? "shaders/kemono/kemono_stage.shader" : "shaders/kemono/kemono_character.shader" );
		if ( (Load( "_BaseMap" ) ?? Load( "_MainTex" )) is { } color ) material.Set( "g_tColor", color );

		if ( outline )
		{
			material.SetFeature( "F_KIND", 4 );
			material.Set( "g_vOutlineColor", Color( "_Outline_Color", N.Vector4.UnitW ) );
			return material;
		}

		switch ( kind )
		{
			case MaterialKind.Toon:
				material.SetFeature( "F_KIND", 1 );
				material.Set( "g_vShadeColor", Color( "_1st_ShadeColor", N.Vector4.One ) );
				material.Set( "g_flToonStep", source.Floats.GetValueOrDefault( "_BaseColor_Step", 0.42f ) );
				break;
			case MaterialKind.Eye:
				material.SetFeature( "F_KIND", 2 );
				material.Set( "g_vEyeColor", Color( "_BaseColor", N.Vector4.Zero ) * source.Floats.GetValueOrDefault( "_GlowAmount" ) );
				break;
			case MaterialKind.Cheek:
				material.SetFeature( "F_KIND", 5 );
				break;
			case MaterialKind.Cellien:
				material.SetFeature( "F_KIND", 3 );
				material.Set( "g_flTranslucency", source.Floats.GetValueOrDefault( "_TranspArea", 3f ) );
				break;
			default:
				if ( kind == MaterialKind.Unlit ) material.SetFeature( "F_UNLIT", 1 );
				if ( Load( "_ShadowTex" ) is { } shadow )
				{
					material.SetFeature( "F_SHADOWMAP", 1 );
					material.Set( "g_tShadow", shadow );
				}
				// The one shader of the game's scenery that blends has a tint. The rest cut leaves and grass out, whatever
				// blending their materials were left with.
				if ( source.Colors.ContainsKey( "_TintColor" ) )
				{
					material.Set( "g_vTint", Color( "_TintColor", N.Vector4.One ) );
					material.SetFeature( "F_TRANSLUCENT", 1 );
				}
				if ( source.Floats.GetValueOrDefault( "_CullMode", 2 ) == 0 ) material.SetFeature( "F_RENDER_BACKFACES", 1 );
				break;
		}
		return material;
	}

	/// <summary>Whether it has clear parts: leaves, grass and the painted distance.</summary>
	public static bool HasClear( CharacterAssembler.MaterialRef material ) => material.Floats.GetValueOrDefault( "_DstBlend" ) == 10;

	/// <summary>A gamma-space colour from the game as a linear one, as the engine shades in linear space.</summary>
	Vector4 Color( string name, N.Vector4 fallback )
	{
		var c = source.Colors.GetValueOrDefault( name, fallback );
		return new( MathF.Pow( c.X, 2.2f ), MathF.Pow( c.Y, 2.2f ), MathF.Pow( c.Z, 2.2f ), c.W );
	}
}
