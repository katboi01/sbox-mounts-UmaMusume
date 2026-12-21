using System.Buffers.Binary;
using System.Text;

namespace UnrealEngine4.Formats;

/// <summary>The banks of Wwise, which hold sounds along with what events play. This reads version 140 of them.</summary>
internal sealed class WwiseBanks
{
	const byte Sound = 2, Action = 3, Event = 4, Switch = 6, Blend = 9;
	const int Play = 0x04;

	readonly PakFile pak;
	readonly string folder;
	readonly Dictionary<uint, (string Bank, long Offset, int Size)> media = [];
	readonly Dictionary<uint, (byte Type, byte[] Body)> objects = [];
	readonly Dictionary<uint, List<uint>> children = [];

	/// <summary>Sounds and whether they can be decoded.</summary>
	readonly Dictionary<uint, bool> known = [];

	public WwiseBanks( PakFile pak, string folder )
	{
		this.pak = pak;
		this.folder = folder;
		foreach ( var file in pak.Files.Where( f => f.StartsWith( folder ) && f.EndsWith( ".bnk" ) ).Order() ) ReadBank( file );
		foreach ( var (id, (type, body)) in objects )
		{
			if ( type is not (Sound or >= 5 and <= 7 or >= 9 and <= 13) || Parent( type, body ) is not { } parent || !objects.ContainsKey( parent ) ) continue;
			if ( !children.TryGetValue( parent, out var list ) ) children[parent] = list = [];
			list.Add( id );
		}
	}

	void ReadBank( string file )
	{
		long position = 0, end = pak.SizeOf( file );
		(uint Id, uint Offset, uint Size)[] index = [];
		while ( position + 8 <= end )
		{
			var header = pak.Read( file, position, 8 );
			int size = BinaryPrimitives.ReadInt32LittleEndian( header.AsSpan( 4 ) );
			position += 8;
			if ( size < 0 || position + size > end ) throw new InvalidDataException( $"A part of {file} ends outside of it." );
			switch ( Encoding.ASCII.GetString( header, 0, 4 ) )
			{
				case "DIDX":
					var entries = new ByteReader( pak.Read( file, position, size ) );
					index = new (uint, uint, uint)[size / 12];
					for ( int i = 0; i < index.Length; i++ ) index[i] = (entries.UInt32(), entries.UInt32(), entries.UInt32());
					break;
				case "DATA":
					foreach ( var (id, offset, length) in index ) media.TryAdd( id, (file, position + offset, (int)length) );
					break;
				case "HIRC":
					var reader = new ByteReader( pak.Read( file, position, size ) );
					for ( int count = reader.Int32(); count > 0; count-- )
					{
						byte type = reader.Byte();
						int length = reader.Int32();
						objects.TryAdd( reader.UInt32(), (type, reader.Bytes( length - 4 ).ToArray()) );
					}
					break;
			}
			position += size;
		}
	}

	/// <summary>What a sound or a container is in, or null if it's malformed.</summary>
	static uint? Parent( byte type, byte[] body )
	{
		// Sounds start with their source.
		int at = type == Sound ? 14 : 0;
		if ( body.Length < at + 2 ) return null;
		int effects = body[at + 1];
		at += 2;
		if ( effects > 0 ) at += 1 + effects * 7;
		at += 2 + 1 + 4; // metadata, attachments and the bus
		return body.Length >= at + 4 ? BinaryPrimitives.ReadUInt32LittleEndian( body.AsSpan( at ) ) : null;
	}

	/// <summary>Events are known by a hash of their names.</summary>
	static uint Hash( string name )
	{
		uint hash = 2166136261;
		foreach ( char c in name ) hash = hash * 16777619 ^ char.ToLowerInvariant( c );
		return hash;
	}

	/// <summary>
	/// What an event plays at once. Of every layer, only one of the sounds is heard. Those that can't be decoded are left out.
	/// Switches pick sounds for characters and grounds by their names.
	/// </summary>
	public IEnumerable<uint[]> Layers( string name, params string[] switches )
	{
		var picks = switches.Select( Hash ).ToHashSet();
		return Targets( name ).SelectMany( t => Layers( t, picks ) );
	}

	/// <summary>Everything that an event can play.</summary>
	public IEnumerable<uint> Sounds( string name ) => Targets( name ).SelectMany( Sounds ).Distinct().Where( IsKnown );

	IEnumerable<uint> Targets( string name )
	{
		if ( !objects.TryGetValue( Hash( name ), out var found ) || found.Type != Event ) yield break;
		for ( int i = 0; i < found.Body[0]; i++ )
		{
			if ( !objects.TryGetValue( Number( found.Body, 1 + i * 4 ), out var action ) ) continue;
			if ( action.Type == Action && action.Body[1] == Play ) yield return Number( action.Body, 2 );
		}
	}

	static uint Number( byte[] body, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( body.AsSpan( at ) );

	IEnumerable<uint[]> Layers( uint id, HashSet<uint> picks )
	{
		if ( !objects.TryGetValue( id, out var node ) ) return [];
		switch ( node.Type )
		{
			case Switch when Case( id, node.Body, picks ) is { } chosen:
				return chosen.SelectMany( c => Layers( c, picks ) );
			case Blend:
				return children.GetValueOrDefault( id, [] ).SelectMany( c => Layers( c, picks ) );
			default:
				uint[] sounds = [.. Sounds( id ).Where( IsKnown )];
				return sounds.Length > 0 ? [sounds] : [];
		}
	}

	/// <summary>What a switch plays for one of the picks, or else for its default. Returns null if its cases can't be read.</summary>
	uint[] Case( uint id, byte[] body, HashSet<uint> picks )
	{
		// The list of children comes after many settings. The switch's default is right before it, and its cases follow.
		if ( !children.TryGetValue( id, out var list ) ) return null;
		int at = 4;
		while ( at + 4 + list.Count * 4 <= body.Length && !(Number( body, at ) == list.Count && list.Contains( Number( body, at + 4 ) )) ) at++;
		int position = at + 4 + list.Count * 4;
		if ( at < 5 || position + 4 > body.Length ) return null;
		uint fallback = Number( body, at - 5 );
		uint[] result = null;
		var reader = new ByteReader( body ) { Position = position };
		for ( int count = reader.Int32(); count > 0; count-- )
		{
			uint name = reader.UInt32();
			uint[] nodes = [.. reader.Array( reader.UInt32, 4 )];
			if ( picks.Contains( name ) ) return nodes;
			if ( name == fallback ) result = nodes;
		}
		return result ?? [];
	}

	IEnumerable<uint> Sounds( uint id )
	{
		if ( !objects.TryGetValue( id, out var node ) ) return [];
		if ( node.Type == Sound ) return [Number( node.Body, 5 )];
		return children.TryGetValue( id, out var list ) ? list.Order().SelectMany( Sounds ) : [];
	}

	string Loose( uint id ) => $"{folder}{id}.wem";

	bool IsKnown( uint id )
	{
		if ( known.TryGetValue( id, out bool result ) ) return result;
		const int start = 64;
		byte[] header = media.TryGetValue( id, out var place ) ? pak.Read( place.Bank, place.Offset, Math.Min( start, place.Size ) )
			: pak.Contains( Loose( id ) ) ? pak.Read( Loose( id ), 0, start ) : null;
		return known[id] = header is not null && WwiseSound.IsKnown( header );
	}

	public byte[] Read( uint id ) => pak.Contains( Loose( id ) ) ? pak.Read( Loose( id ) )
		: media.TryGetValue( id, out var place ) ? pak.Read( place.Bank, place.Offset, place.Size ) : throw new FileNotFoundException( $"Sound {id} isn't in any bank." );
}
