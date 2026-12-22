namespace UnrealEngine4.Formats;

/// <summary>
/// A guess at how a material uses its textures and parameters. The nodes between them aren't in cooked games, but their names
/// usually say enough.
/// </summary>
internal sealed class MaterialLook
{
	/// <summary>A texture, and the channel that has the value: 0 to 3 from red to alpha.</summary>
	public readonly record struct Channel( ObjectRef Texture, int Index )
	{
		public bool IsNull => Texture.IsNull;
	}

	enum Role { Unknown, Ignored, Color, Normal, Packed, Roughness, Metalness, Occlusion, Emission, Opacity }

	public ObjectRef Color { get; private set; }
	public ObjectRef Normal { get; private set; }
	public ObjectRef Emission { get; private set; }
	public Channel Roughness { get; private set; }
	public Channel Metalness { get; private set; }
	public Channel Occlusion { get; private set; }
	public Channel Opacity { get; private set; }
	public Color Tint { get; private set; } = global::Color.White;
	public Color EmissionTint { get; private set; } = global::Color.Black;

	/// <summary>The roughness is the texture's times the scale, plus the offset.</summary>
	public float RoughnessScale { get; private set; } = 1;
	public float RoughnessOffset { get; private set; }
	public float MetalnessScale { get; private set; } = 1;
	public float OpacityScale { get; private set; } = 1;

	/// <summary>Is added to the color.</summary>
	public float Lighten { get; private set; }

	/// <summary>How grey the color becomes.</summary>
	public float Desaturation { get; private set; }
	public Vector2 Tiling { get; private set; } = Vector2.One;

	/// <summary>Columns and rows of a sheet with the pictures of an animation.</summary>
	public Vector2 Cells { get; private set; } = Vector2.One;

	/// <summary>How much of the sheet plays each second. It plays backwards below zero.</summary>
	public float SheetsPerSecond { get; private set; }

	/// <summary>The part of each picture that's shown. Pictures are often square, unlike the screens they're on.</summary>
	public Vector2 CellScale { get; private set; } = Vector2.One;
	public Vector2 CellOffset { get; private set; }

	/// <summary>Textures that weren't used, for finding out what's missing.</summary>
	public List<MaterialData.TextureSample> Unknown { get; } = [];

	readonly MaterialData data;

	public MaterialLook( MaterialData data, AssetLibrary library )
	{
		this.data = data;
		foreach ( var sample in data.Textures )
		{
			var properties = library.Properties( sample.Texture );
			var role = RoleOf( sample, properties.Get<string>( "CompressionSettings" ) );
			var texture = sample.Texture;
			switch ( role )
			{
				case Role.Color when Color.IsNull || Fits( texture ) && !Fits( Color ): Color = texture; break;
				case Role.Normal when Normal.IsNull: Normal = texture; break;
				case Role.Emission when Emission.IsNull: Emission = texture; break;
				case Role.Roughness when Roughness.IsNull: Roughness = new( texture, 0 ); break;
				case Role.Metalness when Metalness.IsNull: Metalness = new( texture, 0 ); break;
				case Role.Occlusion when Occlusion.IsNull: Occlusion = new( texture, 0 ); break;
				case Role.Opacity when Opacity.IsNull: Opacity = new( texture, 0 ); break;
				case Role.Packed when Roughness.IsNull:
					var (roughness, metalness, occlusion) = PackingOf( sample );
					Roughness = new( texture, roughness );
					if ( metalness >= 0 ) Metalness = new( texture, metalness );
					if ( occlusion >= 0 ) Occlusion = new( texture, occlusion );
					break;
				case Role.Unknown: Unknown.Add( sample ); break;
			}
		}
		if ( Color.IsNull && Unknown.Count > 0 )
		{
			Color = Unknown[0].Texture;
			Unknown.RemoveAt( 0 );
		}
		// The other textures of screens are for flickering.
		if ( data.Scalars.ContainsKey( MaterialData.SheetSize ) && data.Textures.Find( t => t.Name == "Sprite" ).Texture is { IsNull: false } sheet ) Color = sheet;
		// What's left from the parent of a material that doesn't glow: a white square, or the colors of another object.
		if ( !Emission.IsNull && Emission != Color && (Has( Emission.Name, "basetexture" ) || RoleOf( Emission.Name ) == Role.Color) ) Emission = default;
		// Unlit materials only have a color for what they emit.
		if ( Color.IsNull && data.Shading == "MSM_Unlit" ) (Color, Emission) = (Emission, default);
		ReadColors();
		ReadNumbers();
	}

	/// <summary>Whether a texture shares a word with its material. Materials that blend several are mostly named after the main one.</summary>
	bool Fits( ObjectRef texture ) => data.Name.Split( '_', ' ' )
		.Any( word => word.Length >= 4 && word.ToLowerInvariant() is not ("master" or "inst" or "instance" or "material") && Has( texture.Name, word ) );

	void ReadColors()
	{
		if ( Vector( "base clor multiply", "basecolor", "base color", "color", "colour", "tint", "basecolortint", "diffuse color", "albedo color tint",
			"basecolormultiply", "material color", "paint color", "color 1", "color1", "main color", "glass color", "shadercolor", "ghost color", "star color",
			"starcolor" ) is { } tint ) Tint = tint;
		// Hair that only has a color at each end.
		else if ( Color.IsNull && Vector( "rootcolor" ) is { } root && Vector( "tipcolor" ) is { } tip ) Tint = global::Color.Lerp( root, tip, 0.5f );
		// Without a color or a texture, all that's left is the name.
		else if ( Color.IsNull )
		{
			Tint = NamedColor( data.Name );
			if ( Has( data.Name, "glow", "emissive" ) ) EmissionTint = Tint;
		}

		bool isLit = data.Shading != "MSM_Unlit";
		var glow = Vector( "emissive color", "emissivecolor", "emissive color multi", "emission color", "emissive", "glow color" );
		float strength = Scalar( "emissive multiplyer", "emissive multiplier", "emissivemultiplier", "emissive multiply", "emissive strength", "emissivestrenght",
			"emissivestrength", "emissivepower", "emissive power", "emissive", "emissive intensity", "glow", "emissiveamount", "brightness" ) ?? 1;
		if ( !Emission.IsNull ) EmissionTint = (glow ?? global::Color.White) * strength;
		else if ( isLit && glow is not null && Color.IsNull ) EmissionTint = glow.Value * strength;
		else if ( isLit && Color.IsNull && data.Scalars.TryGetValue( "Glow", out float amount ) ) EmissionTint = Tint * amount;
	}

	void ReadNumbers()
	{
		if ( Roughness.IsNull )
		{
			RoughnessScale = 0;
			RoughnessOffset = Scalar( "roughness", "rough", "roughness adjust" ) ?? 0.5f;
		}
		else
		{
			RoughnessOffset = Scalar( "roughness adjust", "roughnessadjust", "roughness add" ) ?? 0;
			RoughnessScale = Scalar( "roughnessmult", "roughness multi", "roughness multiply", "roughness multiplier", "roughness intensity", "roughness strength" ) ?? 1;
		}
		if ( Metalness.IsNull ) MetalnessScale = Math.Clamp( Scalar( "metallic", "metalness", "metal" ) ?? 0, 0, 1 );
		else MetalnessScale = Scalar( "metallic multi", "metallicmult", "metallic multiply", "metallic intensity" ) ?? 1;

		Lighten = Scalar( "lighten" ) ?? 0;
		Desaturation = Math.Clamp( Scalar( "saturations", "desaturation", "desaturate" ) ?? 0, 0, 1 );
		if ( Scalar( "opacity", "masteropacity", "transparency", "glassminopacity", "alpha" ) is { } opacity ) OpacityScale = Math.Clamp( opacity, 0, 1 );
		else if ( Color.IsNull && Opacity.IsNull && data.Blend == BlendMode.Translucent )
			OpacityScale = data.Name.Contains( "glass", StringComparison.OrdinalIgnoreCase ) ? 0.15f : 0.5f;
		if ( data.Name is "Full_transparent" or "AlreadyRecivedCoin" ) OpacityScale = 0;
		// Shells in front of eyes that only make them a bit darker or softer.
		if ( data.Blend == BlendMode.Translucent && Has( data.Name, "eye_occlusion", "eyeblend" ) ) OpacityScale = 0;

		if ( Scalar( "tiling", "tile", "uv tiling", "uvtile", "uv_tiling", "texture tiling", "scale cloth texture" ) is { } tiling and > 0 ) Tiling = tiling;
		else if ( Scalar( "rowsandcolumns" ) is { } cells and >= 1 ) (Cells, SheetsPerSecond) = (cells, Scalar( "speed" ) ?? 0);
		else if ( Scalar( "columns_count" ) is { } columns and >= 1 && Scalar( "rows_count" ) is { } rows and >= 1 )
			(Cells, SheetsPerSecond) = (new( columns, rows ), Scalar( "phase_speed" ) ?? 0);
		else if ( Scalar( MaterialData.SheetSize ) is { } size and >= 1 )
		{
			(Cells, SheetsPerSecond) = (size, Scalar( "speed" ) ?? 0);
			if ( Scalar( "zoom" ) is { } zoom and > 0 ) CellScale = 1 / zoom;
			CellOffset = new( Scalar( "x_uv" ) ?? 0, Scalar( "y_uv" ) ?? 0 );
			// These are all screens, which have light of their own and hardly reflect any.
			(Emission, EmissionTint, Tint) = (Color, global::Color.White * (Scalar( "brightness" ) ?? 1), global::Color.Black);
		}
	}

	float? Scalar( params string[] names )
	{
		foreach ( var name in names )
			if ( data.Scalars.TryGetValue( name, out float value ) ) return value;
		return null;
	}

	Color? Vector( params string[] names )
	{
		foreach ( var name in names )
			if ( data.Vectors.TryGetValue( name, out var value ) ) return value;
		return null;
	}

	static Color NamedColor( string name )
	{
		var words = Simplify( name ).Split( '_' );
		if ( Has( name, "black", "dark" ) ) return global::Color.Black;
		if ( Has( name, "white" ) ) return new( 0.8f, 0.8f, 0.8f );
		if ( words.Contains( "red" ) ) return new( 0.5f, 0.02f, 0.02f );
		if ( Has( name, "green" ) ) return new( 0.05f, 0.5f, 0.05f );
		if ( words.Contains( "orange" ) ) return new( 0.8f, 0.2f, 0.01f );
		return new( 0.18f, 0.18f, 0.18f );
	}

	static bool Has( string name, params string[] parts ) => parts.Any( p => name.Contains( p, StringComparison.OrdinalIgnoreCase ) );

	static Role RoleOf( MaterialData.TextureSample sample, string compression )
	{
		if ( compression == "TC_Normalmap" || sample.Sampler == "SAMPLERTYPE_Normal" ) return Role.Normal;
		// Fonts and pictures that the engine puts in at runtime.
		if ( sample.Texture.Class is not (null or "Texture2D") || sample.Texture.Package.StartsWith( "/Engine/EngineMaterials/" ) ) return Role.Ignored;
		var role = sample.Name is null ? Role.Unknown : RoleOf( sample.Name );
		return role is Role.Unknown ? RoleOf( sample.Texture.Name ) : role;
	}

	static Role RoleOf( string name )
	{
		var words = Simplify( name );
		if ( PackingOf( name ) is not null ) return Role.Packed;
		if ( Has( words, "normal", "nomal", "nrm" ) || words.EndsWith( "_n" ) ) return Role.Normal;
		if ( Has( words, "basecolo", "base_colo", "albedo", "diffuse", "bacecolo" ) || words.EndsWith( "_d" ) || words.EndsWith( "_bc" ) || words.EndsWith( "_a" )
			|| words is "color" or "colour" or "sheet" ) return Role.Color;
		if ( Has( words, "blendfunc", "variation", "scanline", "crtsim", "wireframe", "bump", "macro", "_msk", "masks", "paintlayer", "panner", "noise", "gradient", "grunge", "dirt", "grime", "scratch", "cloud", "detail", "refraction", "displace", "height", "smudge", "caustic", "lightfunction",
			"colormask", "distort", "whitesquare", "flowmap" ) ) return Role.Ignored;
		if ( Has( words, "emiss", "emmis", "glow", "selfillum" ) || words.EndsWith( "_e" ) || words == "em" ) return Role.Emission;
		if ( Has( words, "opacity", "alpha", "transparen" ) || words.EndsWith( "_o" ) || words.EndsWith( "mask" ) || words.EndsWith( "_m" ) && words.StartsWith( "decal" ) ) return Role.Opacity;
		if ( Has( words, "rough" ) || words.EndsWith( "_r" ) ) return Role.Roughness;
		if ( Has( words, "metal" ) ) return Role.Metalness;
		if ( Has( words, "occlusion", "ambient" ) || words == "ao" || words.EndsWith( "_ao" ) ) return Role.Occlusion;
		if ( Has( words, "spec" ) || words.EndsWith( "_s" ) ) return Role.Ignored;
		return Role.Unknown;
	}

	static string Simplify( string name ) => name.Trim().ToLowerInvariant().Replace( ' ', '_' );

	/// <summary>Names for textures with several values, and the channels of roughness, metalness and occlusion.</summary>
	static readonly (string Name, (int, int, int) Channels)[] Packings =
	[
		("occlusionroughnessmetallic", (1, 2, 0)), ("aoroughmetal", (1, 2, 0)), ("aoroughnessmetal", (1, 2, 0)), ("occroughmetal", (1, 2, 0)), ("ocroughm", (1, 2, 0)), ("ocrughm", (1, 2, 0)),
		("orm", (1, 2, 0)), ("arm", (1, 2, 0)), ("metallicroughnessao", (1, 0, 2)), ("mrao", (1, 0, 2)), ("mra", (1, 0, 2)), ("rma", (0, 1, 2)), ("ram", (0, 2, 1)),
		("roughnessmetallicao", (0, 1, 2)), ("roughmetalao", (0, 1, 2)), ("srmh", (1, 2, -1)), ("metallicroughness", (1, 0, -1)), ("packed", (1, 2, 0)), ("mro", (1, 0, 2))
	];

	static (int, int, int)? PackingOf( string name )
	{
		var words = Simplify( name );
		// Some say which channel has what, as in AO (R) Roughness (G) Metallic (B).
		var joined = words.Replace( "_", "" ).Replace( "(r)", "" ).Replace( "(g)", "" ).Replace( "(b)", "" ).Replace( "(a)", "" );
		foreach ( var (known, channels) in Packings )
		{
			// Short names have to be words by themselves, as they're in names like storm too.
			if ( known.Length > 4 ? joined.Contains( known ) : words.Split( '_', '.', '-' ).Contains( known ) ) return channels;
		}
		return null;
	}

	static (int, int, int) PackingOf( MaterialData.TextureSample sample ) =>
		(sample.Name is null ? null : PackingOf( sample.Name )) ?? PackingOf( sample.Texture.Name ) ?? (1, 2, 0);
}
