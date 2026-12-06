using System.Collections;
using System.Collections.Generic;

namespace MisterGames.Feedback {

    public enum FeedbackEventParamType {
        String,
        Int,
        Float,
        Bool,
    }

    public readonly struct FeedbackEventParam {

        public readonly string key;
        public readonly FeedbackEventParamType type;
        public readonly string stringValue;
        public readonly int intValue;
        public readonly float floatValue;
        public readonly bool boolValue;

        public FeedbackEventParam(string key, string value) : this(key, FeedbackEventParamType.String, value, 0, 0f, false) { }
        public FeedbackEventParam(string key, int value) : this(key, FeedbackEventParamType.Int, null, value, 0f, false) { }
        public FeedbackEventParam(string key, float value) : this(key, FeedbackEventParamType.Float, null, 0, value, false) { }
        public FeedbackEventParam(string key, bool value) : this(key, FeedbackEventParamType.Bool, null, 0, 0f, value) { }

        private FeedbackEventParam(string key, FeedbackEventParamType type, string stringValue, int intValue, float floatValue, bool boolValue) {
            this.key = key;
            this.type = type;
            this.stringValue = stringValue;
            this.intValue = intValue;
            this.floatValue = floatValue;
            this.boolValue = boolValue;
        }

        public FeedbackEventParam WithString(string value) {
            return new FeedbackEventParam(key, type, value, intValue, floatValue, boolValue);
        }
    }

    public sealed class FeedbackEventParams : IEnumerable<FeedbackEventParam> {

        private readonly List<FeedbackEventParam> _params = new();

        public int Count => _params.Count;
        public FeedbackEventParam this[int index] => _params[index];

        public void Add(string key, string value) => _params.Add(new FeedbackEventParam(key, value));
        public void Add(string key, int value) => _params.Add(new FeedbackEventParam(key, value));
        public void Add(string key, float value) => _params.Add(new FeedbackEventParam(key, value));
        public void Add(string key, bool value) => _params.Add(new FeedbackEventParam(key, value));

        public void Clear() => _params.Clear();

        public List<FeedbackEventParam>.Enumerator GetEnumerator() => _params.GetEnumerator();
        IEnumerator<FeedbackEventParam> IEnumerable<FeedbackEventParam>.GetEnumerator() => _params.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _params.GetEnumerator();
    }

}
