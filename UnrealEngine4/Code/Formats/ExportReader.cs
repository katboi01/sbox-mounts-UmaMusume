namespace UnrealEngine4.Formats;

/// <summary>Reads one object of a package.</summary>
internal sealed class ExportReader( UnrealPackage package, ReadOnlyMemory<byte> data ) : ByteReader( data )
{
	public UnrealPackage Package => package;
	public string Name() => package.ReadName( this );
	public ObjectRef Reference() => package.Reference( Int32() );

	public BulkData Bulk()
	{
		uint flags = UInt32();
		bool isLarge = (flags & BulkData.LargeSizes) != 0;
		long count = isLarge ? Int64() : Int32();
		long size = isLarge ? Int64() : UInt32();
		var bulk = new BulkData( package, flags, checked((int)size), Int64() );
		if ( (flags & BulkData.Compressed) != 0 ) throw new NotSupportedException( "Compressed bulk data isn't supported." );
		return bulk.IsInline && count > 0 ? bulk with { Inline = Bytes( bulk.Size ).ToArray() } : bulk;
	}
}

/// <summary>Large data that isn't necessarily next to the object it belongs to.</summary>
internal sealed record BulkData( UnrealPackage Package, uint Flags, int Size, long Offset, byte[] Inline = null )
{
	public const uint EndOfFile = 0x1, Unused = 0x20, Compressed = 0x92, SeparateFile = 0x100, Optional = 0x800, LargeSizes = 0x2000, Absolute = 0x10000;

	public bool IsSeparate => (Flags & SeparateFile) != 0;
	public bool IsOptional => (Flags & Optional) != 0;

	/// <summary>Whether the offset counts from where the bulk data of the package starts, instead of from the start of its file.</summary>
	public bool IsRelative => (Flags & Absolute) == 0;
	public bool IsInline => (Flags & (SeparateFile | Optional | EndOfFile | Unused)) == 0;
	public bool IsEmpty => Size == 0 || (Flags & Unused) != 0;

	public byte[] Read()
	{
		if ( IsEmpty ) return [];
		var data = new byte[Size];
		Read( data );
		return data;
	}

	public void Read( Span<byte> data )
	{
		if ( Inline is not null ) Inline.AsSpan( 0, data.Length ).CopyTo( data );
		else Package.ReadBulk( this, data );
	}
}
