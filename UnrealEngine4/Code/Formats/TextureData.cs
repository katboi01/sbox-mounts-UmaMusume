namespace UnrealEngine4.Formats;

/// <summary>An image with its smaller sizes, compressed for graphics cards.</summary>
internal sealed class TextureData
{
	/// <summary>The number of slices has flags in its highest bits.</summary>
	const uint SliceMask = 0x3FFFFFFF, HasOptionalData = 0x40000000;

	public readonly record struct Mip( BulkData Data, int Width, int Height );

	/// <summary>Name of the EPixelFormat, like PF_DXT5.</summary>
	public string Format { get; private init; }
	public int Slices { get; private init; }
	public bool IsLinear { get; private init; }
	public bool IsNormalMap { get; private init; }
	public Mip[] Mips { get; private init; }

	public static TextureData Read( UnrealPackage package, int export )
	{
		var reader = package.Open( export, out var properties );
		reader.StripFlags();
		reader.StripFlags();
		if ( !reader.Bool() ) throw new InvalidDataException( "The texture isn't cooked." );
		if ( reader.Name() == "None" ) throw new InvalidDataException( "The texture has no data." );
		reader.Skip( 8 + 4 + 4 ); // end of this data, width and height
		uint packed = reader.UInt32();
		var format = reader.String();
		if ( (packed & HasOptionalData) != 0 ) reader.Skip( 8 );
		reader.Skip( 4 ); // first mip
		var mips = reader.Array( () =>
		{
			reader.Bool(); // cooked
			var data = reader.Bulk();
			var mip = new Mip( data, reader.Int32(), reader.Int32() );
			reader.Skip( 4 ); // depth
			return mip;
		} );

		var compression = properties.Get( "CompressionSettings", "TC_Default" );
		return new()
		{
			Format = format,
			Slices = (int)(packed & SliceMask),
			IsNormalMap = compression == "TC_Normalmap",
			IsLinear = !properties.Get( "SRGB", true ) || compression is "TC_Normalmap" or "TC_Masks" or "TC_HDR",
			Mips = [.. mips.Where( x => !x.Data.IsEmpty )]
		};
	}
}
