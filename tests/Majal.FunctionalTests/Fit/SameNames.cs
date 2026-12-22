// Features that name their types alike, in one module and in two.
namespace Majal.FunctionalTests.Left
{
    [Module("left")]
    public sealed partial class LeftModule;

    [Feature]
    public static partial class ListThings
    {
        [Get("/left/a"), Public]
        public sealed record Request;

        public sealed record Item(int One);

        [Handle]
        private static Page<Item> Handle(Request request) => new([], null, null);
    }

    [Feature]
    public static partial class ListOthers
    {
        [Get("/left/b"), Public]
        public sealed record Request;

        public sealed record Item(int Two);

        [Handle]
        private static Page<Item> Handle(Request request) => new([], null, null);
    }
}

namespace Majal.FunctionalTests.Right
{
    [Module("right")]
    public sealed partial class RightModule;

    [Feature]
    public static partial class ListThings
    {
        [Get("/right/a"), Public]
        public sealed record Request;

        public sealed record Item(int Three);

        [Handle]
        private static Page<Item> Handle(Request request) => new([], null, null);
    }
}
