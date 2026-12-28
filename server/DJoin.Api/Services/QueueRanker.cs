using DJoin.Api.Data;

namespace DJoin.Api.Services;

/// <summary>
/// Kolejność utworów:
/// 1. "Zagraj następny" (decyzja admina) – na samej górze.
/// 2. Pozostałe: baza = kolejność dodania (FIFO), każdy głos netto (like − hate) przesuwa o 1 pozycję.
/// 3. Gwarancja: utwór nigdy nie stoi więcej niż <c>maxDrop</c> pozycji niżej niż w czystej kolejce FIFO.
///    Ponieważ pozycja FIFO maleje z każdym zagranym utworem, każdy utwór w końcu zostanie zagrany.
/// 4. Ręczne przesunięcia admina (AdminOffset) nakładane na końcu.
/// </summary>
public static class QueueRanker
{
    public static int Score(QueueItem i) => i.Votes.Sum(v => (int)v.Value);

    public static List<QueueItem> Rank(IEnumerable<QueueItem> queued, int maxDrop)
    {
        var all = queued.OrderBy(i => i.Seq).ToList();
        var playNext = all.Where(i => i.PlayNext).OrderBy(i => i.PlayNextAt).ToList();
        var rest = all.Where(i => !i.PlayNext).ToList();

        var fifo = new Dictionary<Guid, int>();
        for (var i = 0; i < rest.Count; i++) fifo[rest[i].Id] = i;
        var score = rest.ToDictionary(i => i.Id, Score);

        var remaining = new List<QueueItem>(rest);
        var result = new List<QueueItem>(rest.Count);
        for (var pos = 0; remaining.Count > 0; pos++)
        {
            // utwór, który spadłby dalej niż maxDrop, musi zająć tę pozycję
            var forced = remaining
                .Where(i => fifo[i.Id] + maxDrop <= pos)
                .OrderBy(i => fifo[i.Id])
                .FirstOrDefault();
            var pick = forced ?? remaining
                .OrderBy(i => fifo[i.Id] - score[i.Id])
                .ThenByDescending(i => score[i.Id])
                .ThenBy(i => fifo[i.Id])
                .First();
            result.Add(pick);
            remaining.Remove(pick);
        }

        foreach (var item in result.Where(i => i.AdminOffset != 0).OrderBy(i => i.Seq).ToList())
        {
            var cur = result.IndexOf(item);
            var target = Math.Clamp(cur + item.AdminOffset, 0, result.Count - 1);
            result.RemoveAt(cur);
            result.Insert(target, item);
        }

        playNext.AddRange(result);
        return playNext;
    }
}

