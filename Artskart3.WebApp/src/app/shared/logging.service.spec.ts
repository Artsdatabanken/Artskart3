import { DOCUMENT } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { environment } from '../../environments/environment';
import { LoggingErrorHandler } from './logging-error-handler';
import { LoggingService } from './logging.service';

const sdk = vi.hoisted(() => ({
  created: vi.fn(),
  loadAppInsights: vi.fn(),
  trackEvent: vi.fn(),
  trackException: vi.fn(),
  trackPageView: vi.fn(),
}));

vi.mock('@microsoft/applicationinsights-web', () => ({
  ApplicationInsights: class {
    loadAppInsights = sdk.loadAppInsights;
    trackEvent = sdk.trackEvent;
    trackException = sdk.trackException;
    trackPageView = sdk.trackPageView;
    constructor() {
      sdk.created();
    }
  },
}));

describe('LoggingService', () => {
  const isProduction = environment.production;
  let consent: boolean;
  let router: { navigated: boolean };
  let browserWindow: EventTarget;

  beforeEach(() => {
    vi.resetAllMocks();
    environment.production = true;
    consent = true;
    router = { navigated: false };
    browserWindow = Object.assign(new EventTarget(), { CookieInformation: { getConsentGivenFor: () => consent } });

    TestBed.configureTestingModule({
      providers: [
        LoggingErrorHandler,
        { provide: DOCUMENT, useValue: { defaultView: browserWindow, querySelectorAll: () => [] } },
        { provide: Router, useValue: router },
      ],
    });
  });

  afterEach(() => {
    environment.production = isProduction;
    vi.restoreAllMocks();
  });

  const sdkLoaded = () => vi.waitFor(() => expect(sdk.loadAppInsights).toHaveBeenCalled());
  const settle = () => new Promise((resolve) => setTimeout(resolve, 20));

  it('sends calls made while the SDK is loading, in order', async () => {
    const service = TestBed.inject(LoggingService);
    service.logEvent('first');
    service.logEvent('second');
    expect(sdk.trackEvent).not.toHaveBeenCalled();

    await vi.waitFor(() => expect(sdk.trackEvent.mock.calls.map(([event]) => event.name)).toEqual(['first', 'second']));
  });

  it('does not load the SDK without consent', async () => {
    consent = false;
    TestBed.inject(LoggingService).logEvent('ignored');
    await settle();

    expect(sdk.created).not.toHaveBeenCalled();
  });

  it('loads the SDK once when consent is given, without the calls made before it', async () => {
    consent = false;
    const service = TestBed.inject(LoggingService);
    service.logEvent('before consent');

    consent = true;
    browserWindow.dispatchEvent(new Event('CookieInformationConsentGiven'));
    browserWindow.dispatchEvent(new Event('CookieInformationConsentGiven'));
    service.logEvent('after consent');

    await vi.waitFor(() => expect(sdk.trackEvent).toHaveBeenCalled());
    expect(sdk.created).toHaveBeenCalledTimes(1);
    expect(sdk.trackEvent.mock.calls.map(([event]) => event.name)).toEqual(['after consent']);
  });

  it('reports the first page view when the navigation ends while the SDK is loading', async () => {
    TestBed.inject(LoggingService);
    router.navigated = true;
    await sdkLoaded();

    expect(sdk.trackPageView).toHaveBeenCalledTimes(1);
  });

  it('leaves the first page view to auto route tracking when the SDK loads before the navigation ends', async () => {
    TestBed.inject(LoggingService);
    await sdkLoaded();
    await settle();

    expect(sdk.trackPageView).not.toHaveBeenCalled();
  });

  it('does not report a page view for a page opened before consent', async () => {
    consent = false;
    TestBed.inject(LoggingService);
    router.navigated = true;

    consent = true;
    browserWindow.dispatchEvent(new Event('CookieInformationConsentGiven'));
    await sdkLoaded();
    await settle();

    expect(sdk.trackPageView).not.toHaveBeenCalled();
  });

  it('drops calls when the SDK fails to start', async () => {
    const consoleError = vi.spyOn(console, 'error').mockImplementation(() => undefined);
    sdk.loadAppInsights.mockImplementation(() => {
      throw new Error('blocked');
    });
    TestBed.inject(LoggingService).logEvent('lost');
    await sdkLoaded();
    await settle();

    expect(consoleError).toHaveBeenCalledWith('Failed to initialize Application Insights', expect.any(Error));
    expect(sdk.trackEvent).not.toHaveBeenCalled();
  });

  it('receives unhandled errors, which also reach the console', async () => {
    const consoleError = vi.spyOn(console, 'error').mockImplementation(() => undefined);
    const error = new Error('unhandled');
    TestBed.inject(LoggingErrorHandler).handleError(error);

    expect(consoleError).toHaveBeenCalledWith('ERROR', error);
    await vi.waitFor(() => expect(sdk.trackException).toHaveBeenCalledWith({ exception: error }, undefined));
  });
});
