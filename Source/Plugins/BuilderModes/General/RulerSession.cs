#region ================== Namespaces

using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum RulerSessionState { Idle, Pending, Done }

	// Click grammar of Measure mode, shared by click-move-click and press-drag-release:
	//
	// | event   | Idle         | Pending                  | Done         |
	// |---------|--------------|--------------------------|--------------|
	// | press   | a = b = pos  | b = pos, finish          | a = b = pos  |
	// | move    | ignored      | b = pos                  | ignored      |
	// | release | ignored      | a == b stays, else finish| ignored      |
	public sealed class RulerSession
	{
		private RulerSessionState state = RulerSessionState.Idle;
		private Vector2D start;
		private Vector2D end;

		public RulerSessionState State { get { return state; } }
		public Vector2D Start { get { return start; } }
		public Vector2D End { get { return end; } }

		public RulerSessionState Press(Vector2D pos)
		{
			if(state == RulerSessionState.Pending)
			{
				end = pos;
				state = RulerSessionState.Done;
			}
			else
			{
				start = pos;
				end = pos;
				state = RulerSessionState.Pending;
			}
			return state;
		}

		// True when the free end actually moved
		public bool Move(Vector2D pos)
		{
			if(state != RulerSessionState.Pending || pos == end) return false;
			end = pos;
			return true;
		}

		// A release on the start point keeps it pending, so a plain click arms the second click
		public RulerSessionState Release()
		{
			if(state == RulerSessionState.Pending && start != end) state = RulerSessionState.Done;
			return state;
		}

		public void Clear()
		{
			state = RulerSessionState.Idle;
		}
	}
}
