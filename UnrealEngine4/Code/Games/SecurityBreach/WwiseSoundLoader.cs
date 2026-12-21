using UnrealEngine4.Formats;

namespace UnrealEngine4.SecurityBreach;

internal sealed class WwiseSoundLoader( uint id ) : ResourceLoader<Mount>
{
	protected override object Load() => SoundFile.FromWav( Path, WwiseSound.ToWav( Host.Banks.Read( id ) ) );
}
