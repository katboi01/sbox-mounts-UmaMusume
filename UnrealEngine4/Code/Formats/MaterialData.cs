namespace UnrealEngine4.Formats;

internal enum BlendMode { Opaque, Masked, Translucent, Additive, Modulate }

/// <summary>
/// What's known about a material. Cooked games only have the compiled shaders, but keep the parameters and the textures that
/// materials use.
/// </summary>
internal sealed class MaterialData
{
	/// <param name="Name">Name of the parameter, or null for textures that can't be changed.</param>
	/// <param name="Sampler">How the texture is read, like SAMPLERTYPE_Normal.</param>
	public readonly record struct TextureSample( string Name, ObjectRef Texture, string Sampler );

	/// <summary>The parameter of Security Breach's screens for how many columns and rows of pictures there are.</summary>
	public const string SheetSize = "#_C/R";

	public string Name { get; private set; }
	public BlendMode Blend { get; private set; }
	public string Shading { get; private set; } = "MSM_DefaultLit";
	public string Domain { get; private set; }
	public bool IsTwoSided { get; private set; }
	public float OpacityClip { get; private set; } = 0.3333f;
	public List<TextureSample> Textures { get; } = [];
	public Dictionary<string, float> Scalars { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, Color> Vectors { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Reads a material or an instance of one, along with everything that it's an instance of.</summary>
	public static MaterialData Read( AssetLibrary library, ObjectRef reference )
	{
		var data = new MaterialData { Name = reference.Name };
		var instances = new Stack<PropertyBag>();
		while ( library.TryFind( reference, out var package, out int export ) )
		{
			var properties = package.Properties( export );
			var type = package.ClassName( export );
			if ( type == "Material" )
			{
				data.ReadMaterial( library, package, export, properties );
				break;
			}
			// Instances that a level makes for its objects have no name that says anything.
			if ( type == "MaterialInstanceDynamic" ) data.Name = properties.Reference( "Parent" ).Name ?? data.Name;
			if ( !type.StartsWith( "MaterialInstance" ) && type != "LandscapeMaterialInstanceConstant" ) break;
			if ( instances.Count > 32 ) throw new InvalidDataException( "The material is an instance of itself." );
			instances.Push( properties );
			reference = properties.Reference( "Parent" );
		}
		foreach ( var instance in instances ) data.Override( instance );
		return data;
	}

	void ReadMaterial( AssetLibrary library, UnrealPackage package, int export, PropertyBag properties )
	{
		SetBlend( properties.Get( "BlendMode", "BLEND_Opaque" ) );
		Shading = properties.Get( "ShadingModel", Shading );
		Domain = properties.Get( "MaterialDomain", "MD_Surface" );
		IsTwoSided = properties.Get( "TwoSided", false );
		OpacityClip = properties.Get( "OpacityMaskClipValue", OpacityClip );
		for ( int i = 0; i < package.Exports.Length; i++ )
			if ( package.Exports[i].Outer == export + 1 ) ReadExpression( library, package, i, 0 );
		ReadScreen( properties.Struct( "CachedExpressionData" ).Struct( "Parameters" ) );
	}

	/// <summary>Later versions of the engine keep the parameters in a list instead. Screens can't do without them.</summary>
	void ReadScreen( PropertyBag parameters )
	{
		var names = parameters.Struct( "RuntimeEntries" ).Array<PropertyBag>( "ParameterInfos" ).Select( p => p.Get<string>( "Name" ) ).ToArray();
		if ( !names.Contains( SheetSize ) ) return;
		foreach ( var (name, value) in names.Zip( parameters.Array<float>( "ScalarValues" ) ) )
			if ( name is not null ) Scalars.TryAdd( name, value );
	}

	void ReadExpression( AssetLibrary library, UnrealPackage package, int export, int depth )
	{
		var type = package.ClassName( export );
		if ( !type.StartsWith( "MaterialExpression" ) ) return;
		var properties = package.Properties( export );
		var name = properties.Get<string>( "ParameterName" );
		switch ( type )
		{
			case "MaterialExpressionScalarParameter" when name is not null:
				Scalars.TryAdd( name, properties.Get<float>( "DefaultValue" ) );
				break;
			case "MaterialExpressionVectorParameter" when name is not null:
				Vectors.TryAdd( name, properties.Get( "DefaultValue", Color.Black ) );
				break;
			case "MaterialExpressionMaterialFunctionCall":
				// Functions can have textures and parameters too.
				if ( depth > 4 || !library.TryFind( properties.Reference( "MaterialFunction" ), out var from, out int function ) ) break;
				for ( int i = 0; i < from.Exports.Length; i++ )
					if ( from.Exports[i].Outer == function + 1 ) ReadExpression( library, from, i, depth + 1 );
				break;
			default:
				var texture = properties.Reference( "Texture" );
				if ( !texture.IsNull ) Textures.Add( new( name, texture, properties.Get( "SamplerType", "SAMPLERTYPE_Color" ) ) );
				break;
		}
	}

	void Override( PropertyBag instance )
	{
		foreach ( var value in instance.Array<PropertyBag>( "ScalarParameterValues" ) )
			if ( ParameterName( value ) is { } name ) Scalars[name] = value.Get<float>( "ParameterValue" );
		foreach ( var value in instance.Array<PropertyBag>( "VectorParameterValues" ) )
			if ( ParameterName( value ) is { } name ) Vectors[name] = value.Get<Color>( "ParameterValue" );
		foreach ( var value in instance.Array<PropertyBag>( "TextureParameterValues" ) )
		{
			var name = ParameterName( value );
			var texture = value.Reference( "ParameterValue" );
			if ( name is null || texture.IsNull ) continue;
			bool isFound = false;
			for ( int i = 0; i < Textures.Count; i++ )
			{
				if ( !name.Equals( Textures[i].Name, StringComparison.OrdinalIgnoreCase ) ) continue;
				Textures[i] = Textures[i] with { Texture = texture };
				isFound = true;
			}
			if ( !isFound ) Textures.Add( new( name, texture, "SAMPLERTYPE_Color" ) );
		}

		// The flags for these overrides aren't cooked. Values that are the same as in the parent aren't either.
		var overrides = instance.Struct( "BasePropertyOverrides" );
		if ( overrides.Get<string>( "BlendMode" ) is { } blend ) SetBlend( blend );
		Shading = overrides.Get( "ShadingModel", Shading );
		if ( overrides.Has( "TwoSided" ) ) IsTwoSided = overrides.Get<bool>( "TwoSided" );
		OpacityClip = overrides.Get( "OpacityMaskClipValue", OpacityClip );
	}

	static string ParameterName( PropertyBag value ) => value.Struct( "ParameterInfo" ).Get<string>( "Name" ) ?? value.Get<string>( "ParameterName" );

	void SetBlend( string name ) => Blend = name switch
	{
		"BLEND_Masked" => BlendMode.Masked,
		"BLEND_Translucent" => BlendMode.Translucent,
		"BLEND_Additive" => BlendMode.Additive,
		"BLEND_AlphaComposite" => BlendMode.Translucent,
		"BLEND_Modulate" => BlendMode.Modulate,
		_ => BlendMode.Opaque
	};
}
