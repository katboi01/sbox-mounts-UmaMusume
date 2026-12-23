namespace UnrealEngine4.Formats;

/// <summary>Movement of the bones of a skeleton, in Unreal's space.</summary>
internal sealed class AnimationData
{
	enum Encoding : byte { ConstantKeys, VariableKeys, PerTrack }

	enum Compression : byte { None, Float96NoW, Fixed48NoW, IntervalFixed32NoW, Fixed32NoW, Float32NoW, Identity }

	internal readonly record struct Keys<T>( T[] Values, float[] Frames );

	/// <summary>How a bone moves. Parts without keys stay as they are in the skeleton.</summary>
	public sealed class Track
	{
		public int Bone { get; init; }
		internal Keys<Vector3> Positions, Scales;
		internal Keys<Rotation> Rotations;

		public Transform At( float frame, int frames, Transform pose ) => new(
			Sample( Positions, frame, frames, pose.Position, Vector3.Lerp ),
			Sample( Rotations, frame, frames, pose.Rotation, Rotation.Slerp ),
			Sample( Scales, frame, frames, pose.Scale, Vector3.Lerp ) );

		static T Sample<T>( Keys<T> keys, float frame, int frames, T missing, Func<T, T, float, bool, T> blend )
		{
			var values = keys.Values;
			if ( values is null || values.Length == 0 ) return missing;
			if ( values.Length == 1 ) return values[0];
			if ( keys.Frames is null )
			{
				float at = Math.Clamp( frame / Math.Max( frames - 1, 1 ), 0, 1 ) * (values.Length - 1);
				int key = Math.Min( (int)at, values.Length - 2 );
				return blend( values[key], values[key + 1], at - key, true );
			}
			int next = System.Array.BinarySearch( keys.Frames, frame );
			if ( next >= 0 ) return values[next];
			next = ~next;
			if ( next == 0 ) return values[0];
			if ( next == values.Length ) return values[^1];
			float start = keys.Frames[next - 1];
			return blend( values[next - 1], values[next], (frame - start) / (keys.Frames[next] - start), true );
		}
	}

	public int Frames { get; private init; }
	public float Length { get; private init; }

	/// <summary>How fast the game plays it. It runs from its end to its start if it's negative.</summary>
	public float Speed { get; private init; }
	public bool IsAdditive { get; private init; }

	/// <summary>The character that this was made with, or null if it was the skeleton itself.</summary>
	public string Source { get; private init; }
	public Track[] Tracks { get; private init; }

	public static AnimationData Read( UnrealPackage package, int export )
	{
		var reader = package.Open( export, out var properties );
		reader.Skip( 16 ); // guid of the skeleton
		var (global, _) = reader.StripFlags();
		if ( (global & 1) == 0 ) throw new InvalidDataException( "The animation isn't cooked." );
		if ( !reader.Bool() ) throw new InvalidDataException( "The animation has no data." );
		reader.Skip( 4 ); // size without compression
		var bones = reader.Array( reader.Int32, 4 );
		reader.Array( reader.Name, 8 ); // curves
		byte[] keys = null;
		if ( package.Version >= EngineVersion.V4_27 )
		{
			// The keys are before what says how to read them.
			keys = ReadBytes();
			var codec = reader.String();
			reader.String(); // codec of the curves
			reader.Skip( reader.Count() );
			if ( codec.Contains( "ACL" ) ) throw new NotSupportedException( $"Animations as {codec} aren't supported." );
		}
		int frames = keys is null ? 0 : reader.Int32();
		var encoding = (Encoding)reader.Byte();
		var positionFormat = (Compression)reader.Byte();
		var rotationFormat = (Compression)reader.Byte();
		var scaleFormat = (Compression)reader.Byte();
		if ( keys is null ) frames = reader.Int32();
		else reader.Skip( 4 ); // size of the keys
		int offsetCount = reader.Int32(), scaleOffsetCount = reader.Int32(), scaleStride = reader.Int32();
		if ( keys is null )
		{
			reader.Skip( 4 ); // size of the keys
			keys = ReadBytes();
		}
		var data = new ByteReader( keys );
		var offsets = data.Integers( offsetCount );
		var scaleOffsets = data.Integers( scaleOffsetCount );
		int start = data.Position;

		var tracks = new Track[bones.Length];
		for ( int i = 0; i < tracks.Length; i++ )
		{
			var track = tracks[i] = new() { Bone = bones[i] };
			if ( encoding == Encoding.PerTrack )
			{
				track.Positions = ReadTrack( offsets[i * 2], ReadVector );
				track.Rotations = ReadTrack( offsets[i * 2 + 1], ReadRotation );
				if ( scaleOffsets.Length > 0 ) track.Scales = ReadTrack( scaleOffsets[i], ReadVector );
			}
			else
			{
				track.Positions = ReadKeys( offsets[i * 4], offsets[i * 4 + 1], positionFormat, Compression.None, ReadVector );
				track.Rotations = ReadKeys( offsets[i * 4 + 2], offsets[i * 4 + 3], rotationFormat, Compression.Float96NoW, ReadRotation );
				if ( scaleOffsets.Length > 0 )
					track.Scales = ReadKeys( scaleOffsets[i * scaleStride], scaleOffsets[i * scaleStride + 1], scaleFormat, Compression.None, ReadVector );
			}
		}

		return new()
		{
			Frames = frames,
			Length = properties.Get<float>( "SequenceLength" ),
			Speed = properties.Get( "RateScale", 1f ),
			IsAdditive = properties.Get( "AdditiveAnimType", "AAT_None" ) != "AAT_None",
			Source = properties.Get<string>( "RetargetSource" ),
			Tracks = tracks
		};

		byte[] ReadBytes()
		{
			int size = reader.Int32();
			return reader.Bool() ? reader.Bulk().Read() : reader.Bytes( size ).ToArray();
		}

		// Tracks that have a format each. The mask has the components that are written, and whether there are times.
		Keys<T> ReadTrack<T>( int offset, Func<ByteReader, Compression, int, Vector3, Vector3, T> read )
		{
			// Without data, bones are at their parent and have its rotation. Scales are additions to one.
			if ( offset < 0 ) return new( [read( null, Compression.Identity, 0, default, default )], null );
			data.Position = start + offset;
			uint info = data.UInt32();
			var format = (Compression)(info >> 28);
			int mask = (int)(info >> 24) & 0xF, count = (int)(info & 0xFFFFFF);
			Vector3 low = default, range = default;
			if ( format == Compression.IntervalFixed32NoW )
			{
				for ( int axis = 0; axis < 3; axis++ )
				{
					if ( (mask & (1 << axis)) == 0 ) continue;
					low[axis] = data.Single();
					range[axis] = data.Single();
				}
			}
			var values = new T[count];
			for ( int i = 0; i < count; i++ ) values[i] = read( data, format, mask & 7, low, range );
			return new( values, (mask & 8) != 0 ? ReadFrames( count ) : null );
		}

		// Tracks that share a format, except that single keys aren't compressed.
		Keys<T> ReadKeys<T>( int offset, int count, Compression format, Compression single, Func<ByteReader, Compression, int, Vector3, Vector3, T> read )
		{
			if ( count == 0 || offset < 0 ) return default;
			data.Position = start + offset;
			if ( count == 1 ) format = single;
			Vector3 low = default, range = default;
			if ( format == Compression.IntervalFixed32NoW ) (low, range) = (data.Vector3(), data.Vector3());
			var values = new T[count];
			for ( int i = 0; i < count; i++ ) values[i] = read( data, format, -1, low, range );
			return new( values, encoding == Encoding.VariableKeys && count > 1 ? ReadFrames( count ) : null );
		}

		float[] ReadFrames( int count )
		{
			data.Position = start + (data.Position - start + 3) / 4 * 4;
			var result = new float[count];
			for ( int i = 0; i < count; i++ ) result[i] = frames < 256 ? data.Byte() : data.UInt16();
			return result;
		}
	}

	/// <param name="mask">The components that are written, or -1 if the track doesn't choose them.</param>
	static Vector3 ReadVector( ByteReader reader, Compression format, int mask, Vector3 low, Vector3 range )
	{
		switch ( format )
		{
			case Compression.None or Compression.Float96NoW:
				if ( mask is 0 or -1 ) return reader.Vector3();
				return new( (mask & 1) != 0 ? reader.Single() : 0, (mask & 2) != 0 ? reader.Single() : 0, (mask & 4) != 0 ? reader.Single() : 0 );
			case Compression.Fixed48NoW:
				if ( mask == -1 ) return new Vector3( reader.UInt16() - 32767, reader.UInt16() - 32767, reader.UInt16() - 32767 ) * (128f / 32767);
				return new( (mask & 1) != 0 ? reader.UInt16() - 255 : 0, (mask & 2) != 0 ? reader.UInt16() - 255 : 0, (mask & 4) != 0 ? reader.UInt16() - 255 : 0 );
			case Compression.IntervalFixed32NoW:
				uint bits = reader.UInt32();
				return new( ((bits & 0x3FF) / 511f - 1) * range.x + low.x, ((bits >> 10 & 0x7FF) / 1023f - 1) * range.y + low.y, ((bits >> 21) / 1023f - 1) * range.z + low.z );
			case Compression.Identity: return default;
			default: throw new NotSupportedException( $"Vectors as {format} aren't supported." );
		}
	}

	static Rotation ReadRotation( ByteReader reader, Compression format, int mask, Vector3 low, Vector3 range )
	{
		uint bits;
		switch ( format )
		{
			case Compression.None when mask == -1: return reader.Quaternion();
			case Compression.None or Compression.Float96NoW: return Restore( reader.Vector3() );
			case Compression.Fixed48NoW:
				return Restore( new Vector3( Fixed( 1 ), Fixed( 2 ), Fixed( 4 ) ) );
			case Compression.IntervalFixed32NoW:
				bits = reader.UInt32();
				return Restore( new( ((bits >> 21) / 1023f - 1) * range.x + low.x, ((bits >> 10 & 0x7FF) / 1023f - 1) * range.y + low.y, ((bits & 0x3FF) / 511f - 1) * range.z + low.z ) );
			case Compression.Fixed32NoW:
				bits = reader.UInt32();
				return Restore( new( (bits >> 21) / 1023f - 1, (bits >> 10 & 0x7FF) / 1023f - 1, (bits & 0x3FF) / 511f - 1 ) );
			case Compression.Identity: return Rotation.Identity;
			default: throw new NotSupportedException( $"Rotations as {format} aren't supported." );
		}

		float Fixed( int bit ) => (mask & bit) != 0 ? (reader.UInt16() - 32767) / 32767f : 0;
	}

	static Rotation Restore( Vector3 v ) => new Rotation( v.x, v.y, v.z, MathF.Sqrt( MathF.Max( 0, 1 - v.LengthSquared ) ) ).Normal;
}
