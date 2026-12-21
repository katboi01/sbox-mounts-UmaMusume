using UnrealEngine4.Formats;

namespace UnrealEngine4;

internal sealed class SoundLoader( string package, int export ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var data = SoundData.Read( Host.Library.Open( package ), export, out bool isLooping );
		return SoundFile.FromOgg( Path, data, new SoundFile.LoadOptions { Loop = isLooping } );
	}
}
