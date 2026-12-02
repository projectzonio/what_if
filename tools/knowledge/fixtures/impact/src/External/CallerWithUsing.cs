using Fixtures.Core;

namespace Fixtures.External {
    public class CallerWithUsing {
        public void Go() {
            new OwnedService().Execute();
        }
    }
}
