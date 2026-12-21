using System.Collections.Concurrent;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

/// <summary>A game with cooked content for Unreal Engine 4 in a pak file.</summary>
public abstract class GameMount : BaseGameMount
{
	/// <summary>Folder of the game's own content.</summary>
	protected abstract string Project { get; }
	protected abstract string PakPath { get; }

	/// <summary>Key of the pak in hexadecimal digits, or null if it isn't encrypted.</summary>
	protected virtual string Key => null;
	internal virtual EngineVersion Version => EngineVersion.V4_27;

	BaseFileSystem files;
	PakFile pak;
	readonly Dictionary<string, ResourceLoader> resources = new( StringComparer.OrdinalIgnoreCase );
	readonly List<string> animations = [];
	Lazy<ILookup<string, string>> animationsBySkeleton;
	internal AssetLibrary Library { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		files = SteamAppId is long id ? context.GetFileSystem( id ) : null;
		IsInstalled = files?.FileExists( PakPath ) == true;
	}

	protected override void Shutdown()
	{
		pak?.Dispose();
		pak = null;
		Library = null;
		animationsBySkeleton = null;
		resources.Clear();
		animations.Clear();
	}

	protected override Task Mount( MountContext context )
	{
		pak = new( files.OpenRead( PakPath ), Key );
		Library = new( pak, Project, Version );
		var found = new ConcurrentBag<(string Name, string Class, int Export)>();
		Sandbox.Utility.Parallel.ForEach( Library.Names, name =>
		{
			UnrealPackage package;
			try
			{
				package = Library.Open( name );
			}
			catch ( Exception e )
			{
				Log.Warning( $"{Ident}: {name} can't be read. {e.Message}" );
				return;
			}
			for ( int i = 0; i < package.Exports.Length; i++ )
			{
				if ( package.Exports[i].Outer != 0 || !IsAsset( package.ClassName( i ) ) ) continue;
				found.Add( (name, package.ClassName( i ), i) );
				break;
			}
		} );

		// Levels that others are made of have no place to start at.
		var levelParts = found.Where( x => x.Class == "World" && !IsAlternative( x.Name ) )
			.SelectMany( x => LevelData.Parts( Library, Library.Open( x.Name ) ) ).Select( x => x.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		resources.EnsureCapacity( found.Count );
		foreach ( var (name, type, export) in found.OrderBy( x => x.Name, StringComparer.OrdinalIgnoreCase ) )
		{
			if ( type == "AnimSequence" )
			{
				animations.Add( name );
				continue;
			}
			(ResourceType kind, ResourceLoader loader) = type switch
			{
				"Texture2D" or "TextureCube" => (ResourceType.Texture, (ResourceLoader)new TextureLoader( name, export )),
				"Material" or "MaterialInstanceConstant" => (ResourceType.Material, new MaterialLoader( name, export )),
				"StaticMesh" => (ResourceType.Model, new StaticModelLoader( name, export )),
				"SkeletalMesh" => (ResourceType.Model, new SkeletalModelLoader( name, export )),
				"SoundWave" => (ResourceType.Sound, new SoundLoader( name, export )),
				_ => (ResourceType.Scene, new MapLoader( name, MapTitle( name[(name.LastIndexOf( '/' ) + 1)..] ) ))
			};
			// What comes with the engine is mostly for its editor. Some objects use it.
			if ( name.StartsWith( "/Engine/" ) || (levelParts.Contains( name ) && !IsMaster( name )) ) loader.Flags = ResourceFlags.DeveloperOnly;
			context.Add( kind, name.StartsWith( "/Game/" ) ? name["/Game/".Length..] : name[1..], loader );
			resources[name] = loader;
		}

		animationsBySkeleton = new( () => animations
			.Select( name => (Name: name, Skeleton: AnimationProperties( name ).Reference( "Skeleton" ).Package) )
			.Where( x => x.Skeleton is not null ).ToLookup( x => x.Skeleton, x => x.Name, StringComparer.OrdinalIgnoreCase ) );
		IsMounted = true;
		return Task.CompletedTask;
	}

	static bool IsAsset( string type ) => type is "Texture2D" or "TextureCube" or "Material" or "MaterialInstanceConstant" or "StaticMesh" or "SkeletalMesh"
		or "SoundWave" or "AnimSequence" or "World";

	PropertyBag AnimationProperties( string name )
	{
		var package = Library.Open( name );
		return package.Properties( package.FindExport( "AnimSequence" ) );
	}

	/// <summary>The names of the packages with animations for a skeleton.</summary>
	internal IEnumerable<string> AnimationsFor( ObjectRef skeleton ) => skeleton.IsNull ? [] : animationsBySkeleton.Value[skeleton.Package].Order();

	internal string PathOf( ObjectRef asset ) => asset.IsNull ? null : resources.GetValueOrDefault( asset.Package )?.Path;
	internal ResourceLoader LoaderFor( ObjectRef asset ) => asset.IsNull ? null : resources.GetValueOrDefault( asset.Package );
	internal Texture LoadTexture( ObjectRef asset ) => LoaderFor( asset ) is TextureLoader loader ? Texture.Load( loader.Path ) : null;

	/// <summary>Returns null if there's no such material, or if it's for something else than surfaces.</summary>
	internal Material LoadMaterial( ObjectRef asset ) => LoaderFor( asset ) is MaterialLoader loader ? Material.Load( loader.Path ) : null;

	internal virtual string MapTitle( string name ) => name;

	/// <summary>
	/// Whether a level lists everything that's loaded along with it. Elsewhere, neighboring levels are parts of each other, so following
	/// the parts of parts would lead through the whole game.
	/// </summary>
	internal virtual bool IsMaster( string name ) => false;

	/// <summary>Whether a level that's loaded as a part of another takes the place of something else, so it stays out.</summary>
	internal virtual bool IsAlternative( string name ) => false;

	/// <summary>Whether a blueprint only shows up at certain moments of the game, though nothing in its level says so.</summary>
	internal virtual bool IsHidden( string blueprint ) => false;

	/// <summary>Whether rooms have the shapes of their walls in collisions, unlike in games where players have no body.</summary>
	internal virtual bool HasSolidRooms => false;

	/// <summary>Light that's everywhere in levels. It stands for what surfaces reflect, which is baked into textures.</summary>
	internal virtual float Ambience => 0.04f;
}
