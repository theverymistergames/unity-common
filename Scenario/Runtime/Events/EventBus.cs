using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MisterGames.Common.Data;
using MisterGames.Common.Strings;
using UnityEngine;
using UnityEngine.Pool;

namespace MisterGames.Scenario.Events {

    public sealed class EventBus : IEventBus {

        private const bool EnableLogs = false;
        
        public static readonly IEventBus Main = new EventBus();
        private static readonly EventReference GlobalEvent = new(eventDomain: null, eventId: int.MinValue);

        public event Action<EventReference> OnAnyEventRaised = delegate { };
        public Dictionary<EventReference, int> RaisedEvents { get; } = new();
        
        private readonly HashSet<EventReference> _subIdEventSet = new();
        private readonly MultiValueDictionary<EventReference, object> _listenerTree = new();
        private readonly MultiValueDictionary<(EventReference, Type), object> _streamMap = new();
        private readonly MultiValueDictionary<EventDomain, IEventDomainRunner> _domainRunnerMap = new();

        public void Dispose() {
            _listenerTree.Clear();
            _subIdEventSet.Clear();
            RaisedEvents.Clear();
            _streamMap.Clear();
            _domainRunnerMap.Clear();
        }

        public bool IsRaisedAtLeastOnce(EventReference e) {
            return RaisedEvents.ContainsKey(e);
        }

        public int GetCount(EventReference e) {
            return RaisedEvents.GetValueOrDefault(e, 0);
        }

        public void Raise(EventReference e, int add = 1) {
            if (!IsAllowedEventDomain(e.EventDomain)) return;
            
            SetEventCount(e, RaisedEvents.GetValueOrDefault(e, 0) + add);
            NotifyEventRaised(e);
        }
        
        public void SetCount(EventReference e, int count) {
            if (!IsAllowedEventDomain(e.EventDomain)) return;
            
            SetEventCount(e, count);
            NotifyEventRaised(e);
        }

        public void Publish<T>(EventReference e, T data) {
            if (!IsAllowedEventDomain(e.EventDomain)) return;
            
            NotifyEventRaised(e, data);
        }

        public void PublishGlobal<T>(T data) {
            NotifyEventRaised(GlobalEvent, data);
        }

        public void AddStreamGlobal<T>(IEventStreamWriter<T> streamWriter) {
            var key = (GlobalEvent, typeof(T));
            
            if (!_streamMap.ContainsValue(key, streamWriter)) {
                _streamMap.AddValue(key, streamWriter);
                if (EnableLogs) Log($"added stream [{streamWriter}] for data type {nameof(T)}");
            }
        }

        public void RemoveStreamGlobal<T>(IEventStreamWriter<T> streamWriter) {
            if (_streamMap.RemoveValue((GlobalEvent, typeof(T)), streamWriter)) {
                if (EnableLogs) Log($"removed stream [{streamWriter}] for data type {nameof(T)}");   
            }
        }

        public T ReadStreamGlobal<T>(T defaultValue = default) {
            return GetStreamData(GlobalEvent, defaultValue);
        }

        public void RequestStreamGlobal<T>(T defaultValue = default) {
            NotifyEventRaised(GlobalEvent, GetStreamData(GlobalEvent, defaultValue));
        }

        public void AddStream<T>(EventReference e, IEventStreamWriter<T> streamWriter) {
            var key = (e, typeof(T));
            
            if (!_streamMap.ContainsValue(key, streamWriter)) {
                _streamMap.AddValue(key, streamWriter);
                if (EnableLogs) Log($"added stream [{streamWriter}] for [{e}] with data type {nameof(T)}");
            }
        }

        public void RemoveStream<T>(EventReference e, IEventStreamWriter<T> streamWriter) {
            if (_streamMap.RemoveValue((e, typeof(T)), streamWriter)) {
                if (EnableLogs) Log($"removed stream [{streamWriter}] for [{e}] with data type {nameof(T)}");   
            }
        }

        public void RequestStream<T>(EventReference e, T defaultValue = default) {
            NotifyEventRaised(e, GetStreamData(e, defaultValue));
        }
        
        public T ReadStream<T>(EventReference e, T defaultValue = default) {
            return GetStreamData(e, defaultValue);
        }

        private T GetStreamData<T>(EventReference e, T defaultValue = default) {
            var key = (e, typeof(T));
            int count = _streamMap.GetCount(key);

            for (int i = 0; i < count; i++) {
                if (_streamMap.GetValueAt(key, i) is not IEventStreamWriter<T> stream) continue;
                
                stream.OnWriteStream(ref defaultValue);
            }
            
            return defaultValue;
        }
        
        public void ResetEventsOf(EventDomain eventDomain, bool notify) {
            if (EnableLogs) Log($"reset events of [{eventDomain}] (notify {notify})");
            
            List<EventReference> buffer = null;
            
            foreach (var e in _subIdEventSet) {
                if (e.EventDomain != eventDomain || !RaisedEvents.Remove(e)) continue;

                buffer ??= ListPool<EventReference>.Get();
                buffer.Add(e);
                
                if (notify) NotifyEventRaised(e);
            }

            if (buffer != null) {
                for (int i = 0; i < buffer.Count; i++) {
                    _subIdEventSet.Remove(buffer[i]);
                }
                ListPool<EventReference>.Release(buffer);
            }
            
            var groups = eventDomain.GetEventGroups();
            for (int i = 0; i < groups.Length; i++) {
                ref var group = ref groups[i];
                
                for (int j = 0; j < group.events.Length; j++) {
                    ref var evt = ref group.events[j];
                    var e = new EventReference(eventDomain, evt.id);
                    
                    if (RaisedEvents.Remove(e) && notify) NotifyEventRaised(e);
                }
            }
        }

        public void ResetAllEvents(bool notify) {
            if (EnableLogs) Log($"reset all events (notify {notify})");
            
            if (!notify) {
                RaisedEvents.Clear();
                _subIdEventSet.Clear();
                return;
            }

            int count = RaisedEvents.Count;
            int i = 0;
            
            var buffer = ArrayPool<EventReference>.Shared.Rent(count);
            foreach (var e in RaisedEvents.Keys) {
                buffer[i++] = e;
            }

            RaisedEvents.Clear();
            _subIdEventSet.Clear();
            
            for (i = 0; i < count; i++) {
                NotifyEventRaised(buffer[i]);
            }
            
            ArrayPool<EventReference>.Shared.Return(buffer);
        }

        public void RegisterEventDomainRunner(IEventDomainRunner eventDomainRunner) {
            var eventDomain = eventDomainRunner.GetEventDomain();

            if (!_domainRunnerMap.ContainsValue(eventDomain, eventDomainRunner)) {
                _domainRunnerMap.AddValue(eventDomain, eventDomainRunner);
            }
        }
        
        public void UnregisterEventDomainRunner(IEventDomainRunner eventDomainRunner) {
            var eventDomain = eventDomainRunner.GetEventDomain();
            _domainRunnerMap.RemoveValue(eventDomain, eventDomainRunner);
            
            if (_domainRunnerMap.GetCount(eventDomain) > 0) return;
            
            ResetEventsOf(eventDomain, notify: false);
        }

        private bool IsAllowedEventDomain(EventDomain eventDomain) {
            return eventDomain is null || 
                   !eventDomain.IsExpectingEventDomainRunner() ||
                   _domainRunnerMap.ContainsKey(eventDomain);
        }

        private void SetEventCount(EventReference e, int count) {
            RaisedEvents[e] = count;
            if (e.SubId != 0) _subIdEventSet.Add(e);
            
            if (EnableLogs) Log($"set count [{count}] for [{e}]");
        }

        private void NotifyEventRaised(EventReference e) {
            if (EnableLogs) Log($"raised [{e}] (no data)");

            OnAnyEventRaised.Invoke(e);

            int count = _listenerTree.GetCount(e);
            
            for (int i = 0; i < count; i++) {
                switch (_listenerTree.GetValueAt(e, i)) {
                    case IEventListener interfaceListener:
                        interfaceListener.OnEventRaised(e);
                        break;

                    case Action actionListener:
                        actionListener.Invoke();
                        break;
                }
            }
        }
        
        private void NotifyEventRaised<T>(EventReference e, T data) {
            if (EnableLogs) Log($"raised [{e}] with data [{data}]");

            OnAnyEventRaised.Invoke(e);

            int count = _listenerTree.GetCount(e);
            
            for (int i = 0; i < count; i++) {
                switch (_listenerTree.GetValueAt(e, i)) {
                    case IEventListener<T> interfaceListener:
                        interfaceListener.OnEventRaised(e, data);
                        break;

                    case Action<T> actionListener:
                        actionListener.Invoke(data);
                        break;
                    
                    case IEventListener interfaceListener:
                        interfaceListener.OnEventRaised(e);
                        break;

                    case Action actionListener:
                        actionListener.Invoke();
                        break;
                }
            }
        }

        public void Subscribe(EventReference e, IEventListener listener) {
            SubscribeListener(e, listener);
        }

        public void Unsubscribe(EventReference e, IEventListener listener) {
            UnsubscribeListener(e, listener);
        }

        public void Subscribe<T>(EventReference e, IEventListener<T> listener, bool forceNotify = false) {
            SubscribeListener(e, listener);
            if (forceNotify) RequestStream<T>(e);
        }

        public void Unsubscribe<T>(EventReference e, IEventListener<T> listener) {
            UnsubscribeListener(e, listener);
        }

        public void Subscribe(EventReference e, Action listener) {
            SubscribeListener(e, listener);
        }

        public void Unsubscribe(EventReference e, Action listener) {
            UnsubscribeListener(e, listener);
        }

        public void Subscribe<T>(EventReference e, Action<T> listener) {
            SubscribeListener(e, listener);
        }

        public void Unsubscribe<T>(EventReference e, Action<T> listener) {
            UnsubscribeListener(e, listener);
        }
        
        public void Subscribe<T>(IEventListener<T> listener, bool forceNotify = false) {
            SubscribeListener(GlobalEvent, listener);
            if (forceNotify) RequestStreamGlobal<T>();
        }

        public void Unsubscribe<T>(IEventListener<T> listener) {
            UnsubscribeListener(GlobalEvent, listener);
        }

        public void Subscribe<T>(Action<T> listener, bool forceNotify = false) {
            SubscribeListener(GlobalEvent, listener);
            if (forceNotify) RequestStreamGlobal<T>(default);
        }

        public void Unsubscribe<T>(Action<T> listener) {
            UnsubscribeListener(GlobalEvent, listener);
        }

        private void SubscribeListener(EventReference e, object listener) {
            int count = _listenerTree.GetCount(e);

            for (int i = 0; i < count; i++) {
                if (AreEqualListeners(_listenerTree.GetValueAt(e, i), listener)) return;
            }

            _listenerTree.AddValue(e, listener);
            
            if (EnableLogs) Log($"added listener [{listener}] for [{e}]");
        }

        private void UnsubscribeListener(EventReference e, object listener) {
            if (!_listenerTree.RemoveValue(e, listener)) return;
            
            if (EnableLogs) Log($"removed listener [{listener}] for [{e}]");
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool AreEqualListeners(object l0, object l1) {
            return l0 is not null && l0.Equals(l1);
        }

        [HideInCallstack]
        private static void Log(string message) {
            Debug.Log($"{nameof(EventBus).FormatColorOnlyForEditor(Color.white)}: f {Time.frameCount}, {message}");
        }
    }
    
}
