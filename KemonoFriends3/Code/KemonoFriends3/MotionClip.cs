using N = System.Numerics;

namespace KemonoUnity.KemonoFriends3;

/// <summary>Samples one of the game's generic clips into per-transform tracks.</summary>
internal static class MotionClip
{
	/// <summary>One transform's sampled local values, a frame each, or null for the parts the clip leaves alone.</summary>
	public sealed class Track
	{
		public N.Vector3[] Position;
		public N.Quaternion[] Rotation;
		public N.Vector3[] Scale;
	}

	public static float SampleRate( AnimationData clip ) => clip.SampleRate > 0 ? clip.SampleRate : 30;

	/// <summary>Samples every transform the clip animates at its own frame rate, both ends included.</summary>
	public static (int Frames, Dictionary<uint, Track> Tracks) Sample( AnimationData clip )
	{
		float rate = SampleRate( clip );
		int frames = Math.Max( 1, (int)MathF.Round( (clip.Stop - clip.Start) * rate ) + 1 );
		var tracks = new Dictionary<uint, Track>();
		foreach ( var binding in clip.Bindings )
		{
			if ( binding.Target is not (AnimationData.Target.Position or AnimationData.Target.Rotation or AnimationData.Target.Scale) ) continue;
			if ( !tracks.TryGetValue( binding.Path, out var track ) ) tracks[binding.Path] = track = new Track();
			if ( binding.Target == AnimationData.Target.Rotation )
			{
				track.Rotation = new N.Quaternion[frames];
				for ( int f = 0; f < frames; f++ )
				{
					float time = clip.Start + f / rate;
					int c = binding.Curve;
					track.Rotation[f] = N.Quaternion.Normalize( new( clip.Evaluate( c, time ), clip.Evaluate( c + 1, time ), clip.Evaluate( c + 2, time ), clip.Evaluate( c + 3, time ) ) );
				}
			}
			else
			{
				var values = new N.Vector3[frames];
				for ( int f = 0; f < frames; f++ )
				{
					var v = clip.EvaluateVector( binding.Curve, clip.Start + f / rate );
					values[f] = new( v.x, v.y, v.z );
				}
				if ( binding.Target == AnimationData.Target.Position ) track.Position = values;
				else track.Scale = values;
			}
		}
		return (frames, tracks);
	}

	/// <summary>The hash a binding names a transform by: CRC32 of its path below the animated root, such as "Position/Hip".</summary>
	public static uint PathHash( string path )
	{
		uint crc = 0xFFFFFFFF;
		foreach ( byte b in System.Text.Encoding.UTF8.GetBytes( path ) )
		{
			crc ^= b;
			for ( int k = 0; k < 8; k++ ) crc = (crc >> 1) ^ (0xEDB88320 & (uint)-(int)(crc & 1));
		}
		return ~crc;
	}
}
