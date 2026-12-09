import { HttpContextToken, HttpInterceptorFn } from '@angular/common/http';

export const ANONYMOUS_EXPORT_TOKEN = new HttpContextToken<string | null>(() => null);
export const ANONYMOUS_USER_HEADER = 'X-Anonymous-User-Id';

export const anonymousUserInterceptor: HttpInterceptorFn = (req, next) => {
  const token = req.context.get(ANONYMOUS_EXPORT_TOKEN);
  return next(token ? req.clone({ setHeaders: { [ANONYMOUS_USER_HEADER]: token } }) : req);
};
