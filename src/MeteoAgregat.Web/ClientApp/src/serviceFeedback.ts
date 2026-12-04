import { ApiError, errorMessage } from './api';

let sequence = 0;
export const beginServiceOperation = () => ++sequence;
export interface ServiceFailure {
  scope: string;
  sequence: number;
  text: string;
  network: boolean;
}
export interface ServiceRecovery {
  scope: string;
  sequence: number;
}
export function serviceFailure(scope: string, sequence: number, error: unknown): ServiceFailure {
  return {
    scope,
    sequence,
    text: errorMessage(error),
    network:
      error instanceof ApiError && (error.code === 'network_error' || error.code === 'timeout'),
  };
}
export function clearsServiceFailure(
  failure: ServiceFailure | undefined,
  recovery: ServiceRecovery,
  server = false,
) {
  return (
    !!failure &&
    failure.sequence <= recovery.sequence &&
    (failure.scope === recovery.scope || (server && failure.network))
  );
}
