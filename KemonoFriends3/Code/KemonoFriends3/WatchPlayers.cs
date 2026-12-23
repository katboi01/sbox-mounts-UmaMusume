using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;

namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// Has a character NPC watch a player she sees while she has nothing better to do, for a while at a time. The sandbox's
/// civilians do so on their own, but its soldiers, which she is made from, only look at who they fight or follow.
/// <see cref="Kf3Look"/> turns her head and eyes; the NPC's animation layer turns her body when she stands.
/// </summary>
[Title( "Kemono Friends 3 Watch Players" )]
[Category( "Kemono Friends 3" )]
[Icon( "preview" )]
public sealed class Kf3WatchPlayers : Component
{
	/// <summary>How long she watches and then looks elsewhere, from and to, in seconds.</summary>
	static readonly Vector2 Watch = new( 4, 8 ), Rest = new( 1.5f, 4 );

	/// <summary>How often she looks for a player while there is none, in seconds.</summary>
	const float SearchInterval = 0.25f;

	GameObject watched;
	TimeUntil change;
	bool letGo;

	protected override void OnUpdate()
	{
		// The look target is the host's, and everyone gets it from there.
		if ( !Networking.IsHost || GetComponent<BaseNpc>() is not { } npc || npc.Animation is not { } animation ) return;

		// The schedule that took over has had a frame to look where it wants. If it hasn't, she stops watching.
		if ( letGo )
		{
			letGo = false;
			if ( watched.IsValid() && animation.LookObject == watched && npc.ActiveSchedule is not FollowSchedule ) animation.ClearLookTarget();
			watched = null;
		}

		if ( !IsCalm( npc ) )
		{
			letGo = watched is not null;
			return;
		}

		if ( watched is not null )
		{
			if ( watched.IsValid() && !change ) { Look( animation ); return; }
			animation.ClearLookTarget();
			watched = null;
			change = Game.Random.Float( Rest.x, Rest.y );
			return;
		}

		if ( !change ) return;
		var player = npc.Senses?.FindNearestVisible( "player" );
		if ( !player.IsValid() )
		{
			change = SearchInterval;
			return;
		}
		watched = player;
		change = Game.Random.Float( Watch.x, Watch.y );
		Look( animation );
	}

	/// <summary>Again where the schedule looked elsewhere, as one that guards a post does.</summary>
	void Look( AnimationLayer animation )
	{
		if ( animation.LookObject != watched ) animation.SetLookTarget( watched );
	}

	/// <summary>
	/// Not fighting, searching or following, which look where they need to, and with her weapon lowered: it points where
	/// she looks while it is up.
	/// </summary>
	static bool IsCalm( BaseNpc npc ) =>
		npc.ActiveSchedule is null or { Priority: < SchedulePriorities.Alert } and not FollowSchedule
		&& npc.Animation.WeaponStance == AnimationLayer.WeaponStances.Lowered;
}
