using System;
using System.Collections.Generic;

namespace CodeImp.DoomBuilder.Collab
{
	// One accepted delta with its place in the session's order
	internal sealed class AcceptedDelta
	{
		public readonly long Seq;
		public readonly Delta Delta;

		public AcceptedDelta(long seq, Delta delta)
		{
			Seq = seq;
			Delta = delta;
		}
	}

	// What one submitted delta produced: the sender's answer and, when accepted first time, the broadcast for the others
	internal sealed class SubmitResult
	{
		public readonly Answer ToSender;
		public readonly Broadcast ToOthers;

		public SubmitResult(Answer tosender, Broadcast toothers)
		{
			ToSender = tosender;
			ToOthers = toothers;
		}
	}

	// Orders the session's deltas and accepts or rejects each one whole. No thread and no statics: the host calls it.
	internal sealed class Authority
	{
		private readonly ImageTable table;
		private readonly List<AcceptedDelta> log = new List<AcceptedDelta>();
		private readonly Dictionary<KeyValuePair<int, long>, Answer> answers = new Dictionary<KeyValuePair<int, long>, Answer>();
		private long lastseq;

		// Returns why a created or changed record is refused, or null; unset means records are not looked into
		public Func<byte[], string> RecordCheck;

		public ImageTable Table { get { return table; } }
		public IList<AcceptedDelta> Log { get { return log; } }
		public long LastSeq { get { return lastseq; } }

		public Authority(IEnumerable<TableEntry> start, ImageLimits limits)
		{
			table = new ImageTable(limits, true);
			foreach(TableEntry e in start) table.AddStart(e);
		}

		// A record check that parses with the session's limits
		public static Func<byte[], string> ParseCheck(ImageLimits limits)
		{
			return delegate(byte[] record)
			{
				ElementRecord r;
				string error;
				return ElementRecord.TryParse(record, limits, out r, out error) ? null : error;
			};
		}

		public SubmitResult Submit(Delta d)
		{
			// A delta seen before gets its first answer again
			KeyValuePair<int, long> name = new KeyValuePair<int, long>(d.Peer, d.Number);
			Answer first;
			if(answers.TryGetValue(name, out first)) return new SubmitResult(first, null);

			Clash[] clashes = CheckRecords(d);
			if(clashes == null && table.TryApply(d, lastseq + 1, out clashes, null))
			{
				lastseq++;
				log.Add(new AcceptedDelta(lastseq, d));

				// Stage 5's journal write goes here, before any answer leaves
				Ack ack = new Ack(d.Number, lastseq);
				answers.Add(name, ack);
				return new SubmitResult(ack, new Broadcast(lastseq, d));
			}

			Reject reject = new Reject(d.Number, clashes);
			answers.Add(name, reject);
			return new SubmitResult(reject, null);
		}

		private Clash[] CheckRecords(Delta d)
		{
			if(RecordCheck == null) return null;
			List<Clash> found = null;
			foreach(Change c in d.Changes)
			{
				if(c.Kind == ChangeKind.Remove || c.Record == null) continue;
				string error = RecordCheck(c.Record);
				if(error == null) continue;
				if(found == null) found = new List<Clash>();
				found.Add(new Clash(ClashRule.Record, c.Type, c.Id, -1, 0, error));
			}
			return found == null ? null : found.ToArray();
		}
	}
}
