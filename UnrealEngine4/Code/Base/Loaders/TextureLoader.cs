using UnrealEngine4.Formats;

namespace UnrealEngine4;

internal sealed class TextureLoader( string package, int export ) : ResourceLoader<GameMount>
{
	(TextureData Data, byte[] Pixels)? ready;

	/// <summary>Reads the pixels ahead of time, which can be done on any thread.</summary>
	public void Prepare()
	{
		if ( ready is null ) ready = Read();
	}

	public bool IsReady => ready is not null;

	/// <summary>Forgets the pixels if they weren't used, as when the texture was loaded before.</summary>
	public void Discard() => ready = null;

	(TextureData, byte[]) Read()
	{
		var data = TextureData.Read( Host.Library.Open( package ), export );
		// s&box wants the smallest mip first. The slices of a mip are next to each other in both.
		var pixels = new byte[data.Mips.Sum( m => m.Data.Size )];
		int position = 0;
		foreach ( var mip in data.Mips.Reverse() )
		{
			mip.Data.Read( pixels.AsSpan( position, mip.Data.Size ) );
			position += mip.Data.Size;
		}
		return (data, pixels);
	}

	protected override object Load()
	{
		var (data, pixels) = ready ?? Read();
		ready = null;
		var format = data.Format switch
		{
			"PF_DXT1" => ImageFormat.DXT1,
			"PF_DXT3" => ImageFormat.DXT3,
			"PF_DXT5" => ImageFormat.DXT5,
			"PF_BC4" => ImageFormat.ATI1N,
			"PF_BC5" => ImageFormat.ATI2N,
			"PF_BC6H" => ImageFormat.BC6H,
			"PF_BC7" => ImageFormat.BC7,
			"PF_B8G8R8A8" => ImageFormat.BGRA8888,
			"PF_G8" => ImageFormat.I8,
			"PF_FloatRGBA" => ImageFormat.RGBA16161616F,
			_ => throw new NotSupportedException( $"Textures as {data.Format} aren't supported." )
		};
		var (_, width, height) = data.Mips[0];
		return data.Slices == 6
			? Texture.CreateCube( width, height, format ).WithName( Path ).WithMips( data.Mips.Length ).WithStaticUsage().WithData( pixels ).Finish()
			: Texture.Create( width, height, format ).WithName( Path ).WithMips( data.Mips.Length ).WithStaticUsage().WithData( pixels ).Finish();
	}
}
