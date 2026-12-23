using System.Collections.Concurrent;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

/// <summary>A game with cooked content for Unreal Engine 4 in a pak file.</summary>
public abstract class GameMount : BaseGameMount
{
	/// <summary>Folder of the game's own content.</summary>
	protected abstract string Project { get; }
	protected abstract string PakPath { get; }

	/// <summary>Another pak with the same key, which only owners of an add-on have.</summary>
	protected virtual string AddOnPath => null;

	/// <summary>Key of the pak in hexadecimal digits, or null if it isn't encrypted.</summary>
	protected virtual string Key => null;
	internal virtual EngineVersion Version => EngineVersion.V4_27;

	BaseFileSystem files;
	readonly List<PakFile> paks = [];
	readonly Dictionary<string, ResourceLoader> resources = new( StringComparer.OrdinalIgnoreCase );
	readonly List<string> animations = [];
	readonly List<string> soundEvents = [];
	Lazy<ILookup<string, string>> animationsBySkeleton;
	internal AssetLibrary Library { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		files = SteamAppId is long id ? context.GetFileSystem( id ) : null;
		IsInstalled = files?.FileExists( PakPath ) == true;
	}

	protected override void Shutdown()
	{
		foreach ( var pak in paks ) pak.Dispose();
		paks.Clear();
		Library = null;
		animationsBySkeleton = null;
		resources.Clear();
		animations.Clear();
		soundEvents.Clear();
	}

	protected override Task Mount( MountContext context )
	{
		paks.Add( new( files.OpenRead( PakPath ), Key ) );
		if ( AddOnPath is not null && files.FileExists( AddOnPath ) ) AddAddOn();
		Library = new( paks, Project, Version );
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
			if ( type == "AkAudioEvent" )
			{
				soundEvents.Add( name[(name.LastIndexOf( '/' ) + 1)..] );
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
			if ( name.StartsWith( "/Engine/" ) || IsUnlisted( name ) || (levelParts.Contains( name ) && !IsMaster( name )) ) loader.Flags = ResourceFlags.DeveloperOnly;
			context.Add( kind, name.StartsWith( "/Game/" ) ? name["/Game/".Length..] : name[1..], loader );
			resources[name] = loader;
		}

		animationsBySkeleton = new( () => animations
			.Select( name => (Name: name, Skeleton: AnimationProperties( name ).Reference( "Skeleton" ).Package) )
			.Where( x => x.Skeleton is not null ).ToLookup( x => x.Skeleton, x => x.Name, StringComparer.OrdinalIgnoreCase ) );
		AddExtras( context, paks[0], soundEvents );
		IsMounted = true;
		return Task.CompletedTask;
	}

	/// <summary>The game works without it, such as while it's still being downloaded.</summary>
	void AddAddOn()
	{
		try
		{
			paks.Add( new( files.OpenRead( AddOnPath ), Key ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Ident}: {AddOnPath} can't be read. {e.Message}" );
		}
	}

	static bool IsAsset( string type ) => type is "Texture2D" or "TextureCube" or "Material" or "MaterialInstanceConstant" or "StaticMesh" or "SkeletalMesh"
		or "SoundWave" or "AnimSequence" or "AkAudioEvent" or "World";

	/// <summary>Adds what a game has besides its assets, such as characters that move by themselves.</summary>
	internal virtual void AddExtras( MountContext context, PakFile pak, IReadOnlyList<string> soundEvents ) { }

	/// <summary>The path here of a package of the game.</summary>
	internal string PathOf( string package ) => resources.GetValueOrDefault( package )?.Path;

	PropertyBag AnimationProperties( string name )
	{
		var package = Library.Open( name );
		return package.Properties( package.FindExport( "AnimSequence" ) );
	}

	/// <summary>The names of the packages with animations for a skeleton.</summary>
	internal IEnumerable<string> AnimationsFor( ObjectRef skeleton ) => skeleton.IsNull ? [] : animationsBySkeleton.Value[skeleton.Package].Order();

	/// <summary>The skeletons whose animations a model has. Some are copies of others, and what was made for one fits the other.</summary>
	internal virtual IEnumerable<ObjectRef> SkeletonsOf( string model, ObjectRef skeleton ) => [skeleton];

	/// <summary>The package with the bodies of a model.</summary>
	internal virtual string PhysicsOf( string model, string physics ) => physics;

	/// <summary>Whether an animation goes along with a model on the same skeleton. Several characters can share one.</summary>
	internal virtual bool IsAnimationOf( string model, string animation ) => true;

	/// <summary>How characters play an animation wherever they are, though it's made for one place in a level. Models also have it like that then.</summary>
	internal virtual Staging? StagingOf( string animation ) => null;

	/// <summary>The packages of animations that a model has from characters with other skeletons.</summary>
	internal virtual IEnumerable<string> BorrowedBy( string model ) => [];

	/// <summary>The package of an animation. Some names exist more than once.</summary>
	internal string AnimationNamed( string name ) => animations.Find( a => SkeletalModelLoader.AnimationName( a ) == name );

	private protected void AddCharacters( MountContext context, IEnumerable<Animatronic> characters )
	{
		foreach ( var animatronic in characters )
			foreach ( bool isEnemy in new[] { false, true } )
			{
				if ( isEnemy && animatronic.IsChild || PathOf( animatronic.Model ) is null ) continue;
				var loader = new AnimatronicPrefab( animatronic, isEnemy );
				context.Add( ResourceType.PrefabFile, $"npc/{animatronic.Name}{(isEnemy ? "_enemy" : "")}.prefab", loader );
				loader.Tags.Add( "npc" );
			}
	}

	/// <summary>The sounds that something in the game picks from.</summary>
	internal virtual List<string> SoundPaths( string name, params string[] switches ) => name is not null && PathOf( name ) is { } path ? [path] : [];

	internal virtual List<string> StepSounds( Animatronic animatronic ) => SoundPaths( animatronic.Footsteps );
	internal virtual List<string> StunSounds => [];

	internal ObjectRef SkeletonFor( string animation ) => AnimationProperties( animation ).Reference( "Skeleton" );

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

	/// <summary>Whether a level stays out of the list of maps, though it isn't a part of another.</summary>
	internal virtual bool IsUnlisted( string name ) => false;

	/// <summary>Whether a level that's loaded as a part of another takes the place of something else, so it stays out.</summary>
	internal virtual bool IsAlternative( string name ) => false;

	/// <summary>Whether a blueprint only shows up at certain moments of the game, though nothing in its level says so.</summary>
	internal virtual bool IsHidden( string blueprint ) => false;

	/// <summary>
	/// What the leaf of a door does. Nothing here can open doors, so they're open from the start: they either swing on their hinges or
	/// are gone, when they'd slide into a wall.
	/// </summary>
	internal enum DoorLeaf { None, Swings, Slides }

	/// <summary>Whether a mesh of a blueprint is the leaf of a door that players should get through.</summary>
	internal virtual DoorLeaf DoorLeafOf( string blueprint, string mesh ) => DoorLeaf.None;

	/// <summary>Whether objects of a class are in places where players can stand, for levels without a start.</summary>
	internal virtual bool IsStandInStart( string type ) => false;

	/// <summary>Whether rooms have the shapes of their walls in collisions, unlike in games where players have no body.</summary>
	internal virtual bool HasSolidRooms => false;

	/// <summary>Light that's everywhere in levels. It stands for what surfaces reflect, which is baked into textures.</summary>
	internal virtual float Ambience => 0.04f;
}
