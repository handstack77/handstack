using System;

using Polly.CircuitBreaker;

namespace logger.Entity
{
    public record ApplicationCircuitBreakerPolicy
    {
        public AsyncCircuitBreakerPolicy? ApplicationCircuitBreaker;
    }
}
