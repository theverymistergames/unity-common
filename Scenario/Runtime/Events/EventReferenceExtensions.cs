using System;
using System.Runtime.CompilerServices;

namespace MisterGames.Scenario.Events {

    public static class EventReferenceExtensions {

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int GetCount(this EventReference e) {
            return EventBus.Main.GetCount(e);
        }
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsRaisedAtLeastOnce(this EventReference e) {
            return EventBus.Main.IsRaisedAtLeastOnce(e);
        }
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsCountZero(this EventReference e) {
            return EventBus.Main.GetCount(e) == 0;
        }
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsCountMoreThanZero(this EventReference e) {
            return EventBus.Main.GetCount(e) > 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Publish<T>(this EventReference e, T data) {
            EventBus.Main.Publish(e, data);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Raise(this EventReference e, int add = 1) {
            EventBus.Main.Raise(e, add);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetCount(this EventReference e, int count) {
            EventBus.Main.SetCount(e, count);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ChangeCount(this EventReference e, EventCountMode mode, int count) {
            switch (mode) {
                case EventCountMode.Add:
                    EventBus.Main.Raise(e, count);
                    break;
                case EventCountMode.SetCount:
                    EventBus.Main.SetCount(e, count);
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Subscribe(this EventReference e, IEventListener listener) {
            EventBus.Main.Subscribe(e, listener);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Unsubscribe(this EventReference e, IEventListener listener) {
            EventBus.Main.Unsubscribe(e, listener);
        }
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Subscribe<T>(this EventReference e, IEventListener<T> listener, bool forceNotify = false) {
            EventBus.Main.Subscribe(e, listener, forceNotify);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Unsubscribe<T>(this EventReference e, IEventListener<T> listener) {
            EventBus.Main.Unsubscribe(e, listener);
        }
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Subscribe(this EventReference e, Action listener) {
            EventBus.Main.Subscribe(e, listener);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Unsubscribe(this EventReference e, Action listener) {
            EventBus.Main.Unsubscribe(e, listener);
        }
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Subscribe<T>(this EventReference e, Action<T> listener) {
            EventBus.Main.Subscribe(e, listener);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Unsubscribe<T>(this EventReference e, Action<T> listener) {
            EventBus.Main.Unsubscribe(e, listener);
        }
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void AddStream<T>(this EventReference e, IEventStreamWriter<T> streamWriter) {
            EventBus.Main.AddStream(e, streamWriter);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void RemoveStream<T>(this EventReference e, IEventStreamWriter<T> streamWriter) {
            EventBus.Main.RemoveStream(e, streamWriter);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void RequestStream<T>(this EventReference e, T defaultValue = default) {
            EventBus.Main.RequestStream(e, defaultValue);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static T ReadStream<T>(EventReference e, T defaultValue = default) {
            return EventBus.Main.ReadStream(e, defaultValue);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ResetDomainEvents(this EventDomain eventDomain, bool notify = false) {
            EventBus.Main.ResetEventsOf(eventDomain, notify);
        }
    }

}
