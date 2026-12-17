import { ErrorHandler, inject, Injectable } from '@angular/core';
import { LoggingService } from './logging.service';

@Injectable()
export class LoggingErrorHandler extends ErrorHandler {
  private readonly loggingService = inject(LoggingService);

  override handleError(error: unknown): void {
    super.handleError(error);
    this.loggingService.logException(error as Error);
  }
}
