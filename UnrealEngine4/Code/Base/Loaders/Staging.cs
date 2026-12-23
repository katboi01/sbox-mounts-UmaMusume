namespace UnrealEngine4;

internal enum StagingKind
{
	/// <summary>As in the level, but where the model is.</summary>
	Moved,

	/// <summary>A few steps of a longer way, without getting anywhere, so that they can go on forever.</summary>
	Cycle,

	/// <summary>With the lowest part on the ground at any time, for what happens in front of a camera.</summary>
	Grounded
}

/// <summary>How a character plays an animation that was made for one place in a level.</summary>
/// <param name="First">The frame that a cycle starts with.</param>
/// <param name="Count">The number of frames until a cycle starts over.</param>
internal readonly record struct Staging( StagingKind Kind, int First = 0, int Count = 0 );
