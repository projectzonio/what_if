using Fixtures.Core;

namespace Fixtures.External {
    public class CallerA {
        public void One() { new OwnedService().Run(); }
        public void Two() { new OwnedService().Run(); }
    }
}
