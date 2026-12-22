using System.Buffers.Binary;

namespace UnrealEngine4.Formats;

/// <summary>Sounds of Wwise, which come out as WAV files, or as Ogg files if they're compressed as Vorbis.</summary>
internal static class WwiseSound
{
	const ushort Pcm = 0xFFFE, Adpcm = 0x8311, Vorbis = 0xFFFF;
	const int FrameSize = 36, FrameSamples = 64;

	/// <summary>How the scale of steps grows or shrinks, and the steps for each half of a nibble.</summary>
	static readonly int[] firstSteps = [0, 1, 2, 3, 5, 7, 10, 14], steps = [1, 3, 5, 7, 10, 14, 20, 28];
	static readonly int[] firstChange = [0, 0, 0, 0, 1, 1, 2, 2], change = [-1, 0, 0, 0, 1, 1, 2, 2];

	public static bool IsKnown( ReadOnlySpan<byte> file ) =>
		file.Length >= 22 && file.StartsWith( "RIFF"u8 ) && BinaryPrimitives.ReadUInt16LittleEndian( file[20..] ) is Pcm or Adpcm or Vorbis;

	public static bool IsOgg( ReadOnlySpan<byte> file ) => file.StartsWith( "OggS"u8 );

	public static byte[] Decode( byte[] file )
	{
		ReadOnlySpan<byte> format = default, data = default;
		for ( int at = 12; at + 8 <= file.Length; )
		{
			int size = Math.Min( BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( at + 4 ) ), file.Length - at - 8 );
			if ( size < 0 ) throw new InvalidDataException( "A part of a sound has no size." );
			var chunk = file.AsSpan( at, 4 );
			if ( chunk.SequenceEqual( "fmt "u8 ) ) format = file.AsSpan( at + 8, size );
			else if ( chunk.SequenceEqual( "data"u8 ) ) data = file.AsSpan( at + 8, size );
			at += 8 + size + (size & 1);
		}
		if ( format.Length < 16 ) throw new InvalidDataException( "A sound has no format." );
		int channels = BinaryPrimitives.ReadUInt16LittleEndian( format[2..] ), rate = BinaryPrimitives.ReadInt32LittleEndian( format[4..] );
		if ( channels is < 1 or > 8 ) throw new NotSupportedException( $"A sound has {channels} channels." );
		return BinaryPrimitives.ReadUInt16LittleEndian( format ) switch
		{
			Vorbis => WwiseVorbis.ToOgg( format, data ),
			Adpcm => Wav( DecodeAdpcm( data, channels ), channels, rate ),
			Pcm when BinaryPrimitives.ReadUInt16LittleEndian( format[14..] ) == 16 => Wav( data.ToArray(), channels, rate ),
			var other => throw new NotSupportedException( $"Sounds with format {other:x} aren't supported." )
		};
	}

	/// <summary>Every frame has the two samples before it, a scale, and a nibble for each of the others. Channels take turns.</summary>
	static byte[] DecodeAdpcm( ReadOnlySpan<byte> data, int channels )
	{
		int frames = data.Length / (FrameSize * channels);
		var output = new byte[frames * FrameSamples * channels * 2];
		for ( int f = 0; f < frames; f++ )
			for ( int c = 0; c < channels; c++ )
			{
				var frame = data.Slice( (f * channels + c) * FrameSize, FrameSize );
				int older = BinaryPrimitives.ReadInt16LittleEndian( frame ), last = BinaryPrimitives.ReadInt16LittleEndian( frame[2..] );
				int scale = Math.Min( (int)frame[4], 12 );
				Write( 0, older );
				Write( 1, last );
				for ( int i = 2; i < FrameSamples; i++ )
				{
					int nibble = frame[5 + (i - 2) / 2] >> ((i & 1) * 4) & 15;
					bool isUp = nibble >= 8;
					int size = isUp ? nibble - 8 : 7 - nibble;
					int step = scale switch { 0 => firstSteps[size], < 12 => steps[size] << (scale - 1), _ => 0 };
					scale = scale switch { 0 => firstChange[size], < 12 => Math.Min( scale + change[size], 11 ), _ => 12 };
					int sample = Math.Clamp( (isUp ? step : -step) + 2 * last - older, short.MinValue, short.MaxValue );
					older = last;
					last = sample;
					Write( i, sample );
				}

				void Write( int index, int sample ) =>
					BinaryPrimitives.WriteInt16LittleEndian( output.AsSpan( ((f * FrameSamples + index) * channels + c) * 2 ), (short)sample );
			}
		return output;
	}

	static byte[] Wav( byte[] samples, int channels, int rate )
	{
		using var stream = new MemoryStream( samples.Length + 44 );
		using var writer = new BinaryWriter( stream );
		writer.Write( "RIFF"u8 );
		writer.Write( samples.Length + 36 );
		writer.Write( "WAVEfmt "u8 );
		writer.Write( 16 );
		writer.Write( (short)1 );
		writer.Write( (short)channels );
		writer.Write( rate );
		writer.Write( rate * channels * 2 );
		writer.Write( (short)(channels * 2) );
		writer.Write( (short)16 );
		writer.Write( "data"u8 );
		writer.Write( samples.Length );
		writer.Write( samples );
		return stream.ToArray();
	}
}
