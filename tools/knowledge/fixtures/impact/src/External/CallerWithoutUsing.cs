using Fixtures.Unrelated;

namespace Fixtures.External {
    public class CallerWithoutUsing {
        public void Go() {
            new UnrelatedService().Execute();
        }
    }
}
