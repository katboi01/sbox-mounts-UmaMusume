using System.Collections.Concurrent;

namespace UnrealEngine4.Formats;

/// <summary>Finds packages by the names that they have in the game.</summary>
internal sealed class AssetLibrary
{
	readonly ConcurrentDictionary<string, Lazy<UnrealPackage>> packages = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<(UnrealPackage, int), PropertyBag> templates = new();

	/// <param name="paks">The game and what was added to it.</param>
	/// <param name="project">Folder of the game's own content, which it calls /Game.</param>
	public AssetLibrary( IEnumerable<PakFile> paks, string project, EngineVersion version )
	{
		foreach ( var (pak, file) in paks.SelectMany( pak => pak.Files.Select( file => (pak, file) ) ) )
		{
			if ( !file.EndsWith( ".uasset" ) && !file.EndsWith( ".umap" ) ) continue;
			const string content = "/Content/";
			int folder = file.IndexOf( content );
			if ( folder < 0 ) continue;
			var root = file[(file.LastIndexOf( '/', folder - 1 ) + 1)..folder];
			if ( root == project ) root = "Game";
			var name = $"/{root}/{file[(folder + content.Length)..file.LastIndexOf( '.' )]}";
			packages[name] = new( () => new( pak, file, name, version ) );
		}
	}

	public IEnumerable<string> Names => packages.Keys;

	/// <summary>Opens a package, or returns null if the game doesn't have it, like those with native classes.</summary>
	public UnrealPackage Open( string name ) => name is not null && packages.TryGetValue( name, out var package ) ? package.Value : null;

	public bool TryFind( ObjectRef reference, out UnrealPackage package, out int export )
	{
		package = Open( reference.Package );
		export = package?.FindExport( reference ) ?? -1;
		return export >= 0;
	}

	/// <summary>The properties of an object without those of its template.</summary>
	public PropertyBag Properties( ObjectRef reference ) =>
		TryFind( reference, out var package, out int export ) ? package.Properties( export ) : PropertyBag.Empty;

	/// <summary>The properties of an object, with those of the blueprints that it's made from as their defaults.</summary>
	public PropertyBag Resolve( UnrealPackage package, int export )
	{
		var template = package.Reference( package.Exports[export].Template );
		if ( !TryFind( template, out var from, out int index ) || (from == package && index == export) ) return package.Properties( export );
		var defaults = templates.GetOrAdd( (from, index), key => Resolve( key.Item1, key.Item2 ) );
		return package.Properties( export ).WithDefaults( defaults );
	}
}
