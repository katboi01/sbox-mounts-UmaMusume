namespace UnrealEngine4.Formats;

/// <summary>Finds what an animation blueprint plays when it starts.</summary>
internal sealed class AnimationBlueprint
{
	const string NodePrefix = "AnimGraphNode_";

	readonly KeyValuePair<(string Name, int Index), object>[] nodes;
	readonly PropertyBag[] machines;

	AnimationBlueprint( PropertyBag blueprint, PropertyBag defaults )
	{
		nodes = [.. defaults.All.Where( p => p.Key.Name.StartsWith( NodePrefix ) )];
		machines = [.. blueprint.Array<PropertyBag>( "BakedStateMachines" )];
	}

	/// <summary>Returns the first animation, or null if there's none.</summary>
	public static ObjectRef Start( AssetLibrary library, ObjectRef blueprint )
	{
		if ( !library.TryFind( blueprint, out var package, out int export ) ) return default;
		int defaults = Array.FindIndex( package.Exports, e => e.Name == $"Default__{blueprint.Name}" );
		if ( defaults < 0 ) return default;
		var graph = new AnimationBlueprint( package.Properties( export ), package.Properties( defaults ) );
		int root = Array.FindIndex( graph.nodes, n => n.Key.Name.StartsWith( NodePrefix + "Root" ) );
		return root < 0 ? default : graph.Visit( root, [] );
	}

	ObjectRef Visit( int index, HashSet<int> visited )
	{
		if ( index < 0 || index >= nodes.Length || !visited.Add( index ) || nodes[index].Value is not PropertyBag node ) return default;
		var type = nodes[index].Key.Name[NodePrefix.Length..];
		if ( type.StartsWith( "SequencePlayer" ) || type.StartsWith( "SequenceEvaluator" ) ) return node.Reference( "Sequence" );
		if ( type.StartsWith( "StateMachine" ) )
		{
			var machine = machines.ElementAtOrDefault( node.Get( "StateMachineIndexInClass", 0 ) );
			var state = machine?.Array<PropertyBag>( "States" ).ElementAtOrDefault( machine.Get( "InitialState", 0 ) );
			// These are counted from the last one.
			return state is null ? default : Visit( nodes.Length - 1 - state.Get( "StateRootNodeIndex", 0 ), visited );
		}
		foreach ( var (_, value) in node.All )
		{
			var links = value is object[] array ? array.OfType<PropertyBag>() : value is PropertyBag link ? [link] : [];
			foreach ( var pose in links )
				if ( pose.Has( "LinkID" ) && Visit( pose.Get( "LinkID", -1 ), visited ) is { IsNull: false } found ) return found;
		}
		return default;
	}
}
