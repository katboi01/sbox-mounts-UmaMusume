namespace UnrealEngine4;

/// <summary>
/// What a player sees as an animatronic gets them. The game's animations move the camera along with the character. It's a camera of its own,
/// since players that died already have one that looks at their body. Only the victim's machine has this.
/// </summary>
[Title( "Jumpscare" ), Category( "Five Nights at Freddy's" )]
public sealed class Jumpscare : Component
{
	const float Length = 2, FadeTime = 0.15f, LungeTime = 0.5f;
	const float NearestFace = 18, UsualDistance = 30, OtherDistance = 42, FarthestFace = 48, EyesToDistance = 5.4f;
	const float LightInner = 15.2f, LightOuter = 32;

	/// <summary>How far the light is behind the camera.</summary>
	const float LightDistance = 21;

	/// <summary>Where the camera can be above the ground that the victim stood on.</summary>
	const float LowestView = 30, LowestFace = 36, HighestFace = 80, FarthestStart = 110;

	/// <summary>The ground where the victim stood.</summary>
	Vector3 ground;

	/// <summary>Where the clip plays to have its camera where the victim was.</summary>
	Vector3? shift;

	/// <summary>How high the face is on the character as it stands.</summary>
	float faceHeight;

	SkinnedModelRenderer renderer;

	/// <summary>Whoever did it, who would be there twice.</summary>
	SkinnedModelRenderer killer;
	int frames;
	CameraComponent camera;
	SpotLight light;
	Animatronic animatronic;

	/// <summary>The middle of the face, in the space of its bone.</summary>
	Vector3 eyes;

	/// <summary>How far the camera is from it in the end.</summary>
	float nearest;
	SoundHandle sound;
	TimeSince start = 0;

	internal static void Show( Scene scene, Animatronic animatronic, Model model, Transform place, Vector3 victim, List<string> sounds, SkinnedModelRenderer killer )
	{
		if ( Application.IsHeadless || animatronic is null || model is null ) return;
		foreach ( var old in scene.GetAllComponents<Jumpscare>().ToArray() ) old.GameObject.Destroy();
		using var scope = scene.Push();
		var root = new GameObject( true, "Jumpscare" ) { NetworkMode = NetworkMode.Never, WorldTransform = place };
		root.Flags |= GameObjectFlags.NotSaved;
		var body = new GameObject( root, true, "model" );
		var scare = root.AddComponent<Jumpscare>();
		scare.animatronic = animatronic;
		scare.killer = killer;
		scare.ground = victim;
		scare.faceHeight = Math.Clamp( Animatronic.Eyes( model ).z, LowestFace, HighestFace );
		if ( killer.IsValid() ) killer.RenderOptions.Game = false;
		scare.renderer = body.AddComponent<SkinnedModelRenderer>();
		scare.renderer.Model = model;
		scare.renderer.UseAnimGraph = false;
		(scare.eyes, scare.nearest) = FaceOf( model, animatronic.Face );

		var view = new GameObject( root, true, "camera" );
		scare.camera = view.AddComponent<CameraComponent>();
		scare.camera.IsMainCamera = false;
		// There's nothing to see until the clip has started.
		scare.camera.Enabled = false;
		scare.camera.Priority = 1000;
		scare.camera.ZNear = 1;
		scare.camera.FieldOfView = 75;
		// The body of the victim would be in the way.
		scare.camera.RenderExcludeTags.Add( "ragdoll" );
		scare.camera.RenderExcludeTags.Add( "firstperson" );
		scare.light = new GameObject( view, true, "light" ) { LocalPosition = Vector3.Backward * LightDistance }.AddComponent<SpotLight>();
		scare.light.ConeInner = LightInner;
		scare.light.ConeOuter = LightOuter;
		scare.light.Radius = 400;
		scare.light.LightColor = new Color( 1, 0.9f, 0.78f ) * 1.2f;

		scare.sound = Sounds.Play( root, sounds, isLocal: true );
	}

	protected override void OnUpdate()
	{
		if ( start > Length + FadeTime )
		{
			sound?.Stop( 0.5f );
			GameObject.Destroy();
			return;
		}
		if ( renderer.SceneModel is null ) return;
		var sequence = renderer.Sequence;
		string clip = animatronic.Jumpscare ?? animatronic.Run ?? animatronic.Lunge;
		if ( sequence.Name != clip )
		{
			sequence.Name = clip;
			sequence.Looping = animatronic.Jumpscare is null;
			sequence.Time = 0;
		}
	}

	protected override void OnPreRender()
	{
		Place();
		if ( frames++ == 4 ) camera.Enabled = true;
	}

	protected override void OnDestroy()
	{
		if ( killer.IsValid() ) killer.RenderOptions.Game = true;
	}

	void Place()
	{
		if ( !renderer.IsValid() || !camera.IsValid() || renderer.SceneModel is null ) return;
		Transform view;
		if ( animatronic.Face is null && animatronic.Jumpscare is not null && FindCamera( renderer, out var bone ) )
		{
			// The camera starts where the victim was, and never goes into the ground.
			var clip = bone.Position - renderer.WorldPosition;
			shift ??= (ground - clip).WithZ( ground.z );
			shift += Vector3.Up * Math.Max( ground.z + LowestView - clip.z - shift.Value.z, 0 );
			Move( shift.Value );
			view = new( shift.Value + clip, bone.Rotation * Turn( Animatronic.Camera ) );
		}
		else
		{
			// They come right at the camera, which stays where the victim was. In many clips they jump up from far below the ground, so the
			// character is brought in front of it.
			float distance = MathX.Lerp( FarthestStart, nearest, Math.Clamp( start / LungeTime, 0, 1 ) );
			var body = renderer.WorldTransform;
			var face = renderer.TryGetBoneTransform( animatronic.Face ?? "head", out var head ) ? head.PointToWorld( eyes ) : body.PointToWorld( eyes );
			var forward = body.Rotation.Forward;
			view = new( ground + Vector3.Up * faceHeight, Rotation.LookAt( -forward ) );
			Move( body.Position + view.Position - forward * distance - face );
		}
		// The game shakes the camera all along.
		float time = Time.Now * 2 * MathF.PI / 0.15f;
		view.Rotation *= Rotation.From( MathF.Sin( time ) * 0.5f, MathF.Sin( time * 0.7f + 1 ) * 0.5f, MathF.Sin( time * 1.3f + 2 ) * 0.7f );
		camera.WorldTransform = view.WithScale( 1 );
	}

	/// <summary>The pose of this frame is done already, so what's drawn has to move as well.</summary>
	void Move( Vector3 position )
	{
		renderer.WorldPosition = position;
		renderer.SceneModel.Transform = renderer.WorldTransform;
		renderer.SceneModel.Update( 0 );
	}

	static (Vector3 Middle, float Distance) FaceOf( Model model, string face )
	{
		if ( model.Bones.GetBone( face ?? "head" ) is not { } bone ) return (Animatronic.Eyes( model ), UsualDistance);
		if ( bone.Name != "head" ) return (Vector3.Zero, OtherDistance);
		float distance = model.Bones.GetBone( "eye_L" ) is { } left && model.Bones.GetBone( "eye_R" ) is { } right
			? Math.Clamp( left.LocalTransform.Position.Distance( right.LocalTransform.Position ) * EyesToDistance, NearestFace, FarthestFace ) : UsualDistance;
		// A little below the eyes, so that the mouth is seen too.
		return (bone.LocalTransform.PointToLocal( Animatronic.Eyes( model ) + Vector3.Down * distance * 0.1f ), distance);
	}

	/// <summary>The bone that the game's animations move the camera with.</summary>
	internal static bool FindCamera( SkinnedModelRenderer renderer, out Transform place ) =>
		renderer.TryGetBoneTransform( "Jumpscare_jnt", out place ) || renderer.TryGetBoneTransform( "Jumpscare_Jnt", out place );

	/// <summary>From a rotation of the game to one here.</summary>
	internal static Rotation Turn( Rotation rotation ) => Formats.Space.Rotate( rotation );
}
