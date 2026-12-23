// Features that name their types alike, in one module and in two.
namespace Majal.FunctionalTests.Left
{
    [Module("left")]
    public sealed partial class LeftModule;

    [Get<Anyone>("/left/a")]
    public static partial class ListThings
    {
        public sealed record Request;

        public sealed record Item(int One);

        [Handle]
        private static Page<Item> Handle(Request request) => new([], null, null);
    }

    [Get<Anyone>("/left/b")]
    public static partial class ListOthers
    {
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

    [Get<Anyone>("/right/a")]
    public static partial class ListThings
    {
        public sealed record Request;

        public sealed record Item(int Three);

        [Handle]
        private static Page<Item> Handle(Request request) => new([], null, null);
    }
}
