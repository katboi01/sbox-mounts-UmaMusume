namespace UmaUnity.UmaMusume;

/// <summary>
/// Keeps a racecourse in the environment the server settings choose (<see cref="UmaSettings.RaceSeason"/>,
/// <see cref="UmaSettings.RaceWeather"/>, <see cref="UmaSettings.RaceTime"/>): when they change it switches the course to
/// that environment's textures, scenery and light, all built with the map.
/// </summary>
[Title( "Racecourse Environment" )]
[Category( "Uma Musume" )]
[Icon( "partly_cloudy_day" )]
public sealed class UmaRaceCourse : Component
{
	/// <summary>The course (race_track id).</summary>
	[Property] public int TrackId { get; set; }

	/// <summary>The environment shown (race_env_define resource): its season, weather and time of day.</summary>
	[Property] public int Resource { get; set; }

	[Property] public ModelRenderer Course { get; set; }
	[Property] public ModelCollider Collider { get; set; }
	[Property] public ModelRenderer Backdrop { get; set; }
	[Property] public DirectionalLight Sun { get; set; }
	[Property] public SkyBox2D Sky { get; set; }

	protected override void OnUpdate()
	{
		if ( Sandbox.Mounting.Directory.Get( "umamusume" ) is not Mount { IsMounted: true } mount || !mount.Tracks.TryGetValue( TrackId, out var track ) ) return;
		// Built with the map, so switching only picks models and textures already loaded. The course's nearest
		// environment stands in for one it doesn't have.
		if ( RaceEnvironments.For( mount, track ) is not { } all ) return;
		var wanted = all.Pick( UmaSettings.RaceSeason, UmaSettings.RaceWeather, UmaSettings.RaceTime );
		if ( wanted == Resource || all.Get( wanted ) is not { } environment ) return;
		Resource = wanted;

		if ( Course.IsValid() )
		{
			if ( Course.Model != environment.Course.Model )
			{
				Course.Model = environment.Course.Model;
				if ( Collider.IsValid() ) Collider.Model = environment.Course.Collides ? environment.Course.Model : null;
			}
			Course.MaterialGroup = environment.Group;
		}
		if ( Backdrop.IsValid() ) Backdrop.Model = environment.Backdrop;
		if ( Sun.IsValid() && Sky.IsValid() ) RaceEnvironments.Light( environment, Sun, Sky );
	}
}
