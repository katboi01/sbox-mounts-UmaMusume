namespace UnrealEngine4.Formats;

internal static class SoundData
{
	/// <summary>Reads a sound, which is an Ogg Vorbis file on Windows.</summary>
	public static byte[] Read( UnrealPackage package, int export, out bool isLooping )
	{
		var reader = package.Open( export, out var properties );
		isLooping = properties.Get( "bLooping", false );
		if ( !reader.Bool() ) throw new InvalidDataException( "The sound isn't cooked." );
		if ( !properties.Get( "bStreaming", false ) )
		{
			var formats = reader.Array( () => (Format: reader.Name(), Data: reader.Bulk()) );
			foreach ( var (format, data) in formats )
				if ( format.StartsWith( "OGG" ) ) return data.Read();
			throw new NotSupportedException( $"The sound has no known format, but {string.Join( ", ", formats.Select( x => x.Format ) )}." );
		}

		reader.Skip( 16 ); // guid
		int count = reader.Int32();
		reader.Name(); // format
		using var result = new MemoryStream();
		for ( int i = 0; i < count; i++ )
		{
			reader.Bool(); // cooked
			var data = reader.Bulk();
			reader.Skip( 4 ); // size with padding
			result.Write( data.Read(), 0, reader.Int32() );
		}
		return result.ToArray();
	}
}
