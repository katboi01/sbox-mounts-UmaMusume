namespace UnrealEngine4.SecurityBreach;

internal static class Sounds
{
	const float HearingDistance = 1500;

	/// <summary>Plays one of a few sounds at an object, or right at the listener. Returns null without any.</summary>
	public static SoundHandle Play( GameObject source, List<string> paths, float volume = 1, bool isLocal = false )
	{
		if ( Application.IsHeadless || paths is null || paths.Count == 0 || !source.IsValid() ) return null;
		if ( SoundFile.Load( Game.Random.FromList( paths ) ) is not { } file ) return null;
		var handle = source.PlaySound( new SoundEvent { Sounds = [file], Volume = volume, UI = isLocal, DistanceAttenuation = !isLocal, Distance = HearingDistance } );
		return handle;
	}
}
