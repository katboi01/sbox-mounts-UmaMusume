using UnrealEngine4.Formats;

namespace UnrealEngine4.SecurityBreach;

internal sealed class WwiseSoundLoader( uint id ) : ResourceLoader<Mount>
{
	protected override object Load()
	{
		var data = WwiseSound.Decode( Host.Banks.Read( id ) );
		return WwiseSound.IsOgg( data ) ? SoundFile.FromOgg( Path, data, new SoundFile.LoadOptions() ) : SoundFile.FromWav( Path, data );
	}
}
