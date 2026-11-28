using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;


namespace FluentSensors.Common.UI
{
    // brings an ObservableCollection into a given order with as few moves as possible:
    // the longest run already in the right relative order stays, every other item moves once, right behind the item
    // before it in the new order; a list shows each move by rebuilding that item, so one dragged item is one move
    // and not one per item it passed
    // a move is a remove and an insert: an ItemsControl takes a Move of the collection as a Reset and rebuilds every
    // item, so every graph in it went blank for a frame
    public static class CollectionOrder
    {
        // items holds exactly the keys in order, nothing more and nothing less
        public static void Match<T>(ObservableCollection<T> items, IReadOnlyList<string> order, Func<T, string> keyOf)
        {
            var target = new Dictionary<string, int>();
            for (int i = 0; i < order.Count; i++)
            {
                target[order[i]] = i;
            }
            if (items.Count != order.Count) return;

            var stays = LongestIncreasingRun(items, item => target.TryGetValue(keyOf(item), out int t) ? t : -1);

            for (int t = 0; t < order.Count; t++)
            {
                if (stays.Contains(order[t])) continue;

                int from = IndexOf(items, order[t], keyOf);
                if (from < 0) continue;

                int to = 0;
                if (t > 0)
                {
                    int previous = IndexOf(items, order[t - 1], keyOf);
                    to = from < previous ? previous : previous + 1;
                }
                if (from == to) continue;

                var item = items[from];
                items.RemoveAt(from);
                items.Insert(to, item);
            }

            HashSet<string> LongestIncreasingRun(ObservableCollection<T> list, Func<T, int> rankOf)
            {
                int n = list.Count;
                var length = new int[n];
                var previous = new int[n];
                int best = -1;
                for (int i = 0; i < n; i++)
                {
                    length[i] = 1;
                    previous[i] = -1;
                    for (int j = 0; j < i; j++)
                    {
                        if (rankOf(list[j]) < rankOf(list[i]) && length[j] + 1 > length[i])
                        {
                            length[i] = length[j] + 1;
                            previous[i] = j;
                        }
                    }
                    if (best < 0 || length[i] > length[best]) best = i;
                }

                var run = new HashSet<string>();
                for (int i = best; i >= 0; i = previous[i])
                {
                    run.Add(keyOf(list[i]));
                }
                return run;
            }
        }

        private static int IndexOf<T>(ObservableCollection<T> items, string key, Func<T, string> keyOf)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (keyOf(items[i]) == key) return i;
            }
            return -1;
        }
    }
}
