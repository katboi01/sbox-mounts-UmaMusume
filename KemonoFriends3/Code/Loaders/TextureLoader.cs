namespace KemonoUnity;

internal sealed class TextureLoader( ObjectRef asset ) : ResourceLoader<KemonoFriends3.GameMount>
{
	protected override object Load() => Create( new TextureData( Host.Data, asset ), Path );

	public static Texture Create( TextureData data, string name )
	{
		var pixels = SmallestFirst( data );
		return data.Faces == 6
			? Texture.CreateCube( data.Width, data.Height, data.Format ).WithName( name ).WithMips( data.Mips ).WithStaticUsage().WithData( pixels ).Finish()
			: Texture.Create( data.Width, data.Height, data.Format ).WithName( name ).WithMips( data.Mips ).WithStaticUsage().WithData( pixels ).Finish();
	}

	/// <summary>Creates a texture outside of the mount's resource list, or returns null if it can't be read.</summary>
	/// <param name="upright">
	/// Flip it top to bottom. Unity stores rows bottom first, which suits its meshes' UVs as they are, but an image
	/// shown as it is (an icon or thumbnail) comes out upside down. Only for DXT1, DXT5 and uncompressed textures.
	/// </param>
	public static Texture Load( UnityData game, ObjectRef asset, bool upright = false )
	{
		if ( asset.IsNull || asset.Class != ClassId.Texture2D ) return null;
		try
		{
			var data = new TextureData( game, asset );
			if ( upright && !FlipRows( data ) ) return null;
			return Create( data, data.Name );
		}
		catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
		{
			Log.Trace( e.Message );
			return null;
		}
	}

	/// <summary>Flips each mip top to bottom in place: whole rows, or for DXT the rows of blocks and the rows in each.</summary>
	static bool FlipRows( TextureData data )
	{
		int blockBytes = data.Format switch { ImageFormat.DXT1 => 8, ImageFormat.DXT5 => 16, ImageFormat.RGBA8888 => 0, _ => -1 };
		if ( blockBytes < 0 || data.Faces != 1 ) return false;
		int offset = 0;
		for ( int i = 0; i < data.Mips; offset += data.MipSize( i ), i++ )
		{
			int size = data.MipSize( i ), height = Math.Max( data.Height >> i, 1 );
			var mip = data.Pixels.AsSpan( offset, size );
			int rows = blockBytes == 0 ? height : (height + 3) / 4;
			int stride = size / rows;
			var swap = new byte[stride];
			for ( int top = 0, bottom = rows - 1; top < bottom; top++, bottom-- )
			{
				mip.Slice( top * stride, stride ).CopyTo( swap );
				mip.Slice( bottom * stride, stride ).CopyTo( mip.Slice( top * stride, stride ) );
				swap.CopyTo( mip.Slice( bottom * stride, stride ) );
			}
			if ( blockBytes == 0 ) continue;
			for ( int b = 0; b < size; b += blockBytes )
			{
				var block = mip.Slice( b, blockBytes );
				if ( blockBytes == 16 )
				{
					// DXT5 alpha: two endpoints, then four rows of 12 bits of 3-bit indices.
					ulong bits = 0;
					for ( int k = 0; k < 6; k++ ) bits |= (ulong)block[2 + k] << (8 * k);
					ulong flipped = 0;
					for ( int row = 0; row < 4; row++ ) flipped |= ((bits >> (12 * row)) & 0xFFF) << (12 * (3 - row));
					for ( int k = 0; k < 6; k++ ) block[2 + k] = (byte)(flipped >> (8 * k));
					block = block[8..];
				}
				// Colour: two endpoints, then one byte of 2-bit indices per row.
				block.Slice( 4, 4 ).Reverse();
			}
		}
		return true;
	}

	/// <summary>Unity stores the mips of each face in turn, from large to small. s&amp;box wants every face of a mip together, from small to large.</summary>
	static byte[] SmallestFirst( TextureData data )
	{
		if ( data.Mips == 1 ) return data.Pixels;
		int face = data.Pixels.Length / data.Faces;
		var result = new byte[face * data.Faces];
		int position = 0, offset = face;
		for ( int mip = data.Mips - 1; mip >= 0; mip-- )
		{
			int size = data.MipSize( mip );
			offset -= size;
			for ( int i = 0; i < data.Faces; i++, position += size )
				data.Pixels.AsSpan( i * face + offset, size ).CopyTo( result.AsSpan( position ) );
		}
		return result;
	}
}
