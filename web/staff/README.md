# Робоче місце персоналу

Односторінковий застосунок (SPA) для працівників мережі «Затишок»: React 19, TypeScript, Vite. Працює поверх REST API
(`src/Zatyshok.Api`) і показує кожній ролі лише її розділи; права перевіряє сам API.

## Запуск

Потрібні Node.js 22 і запущений API на `http://localhost:5084` (див. кореневий README).

```bash
cd web/staff
npm ci
npm run dev        # http://localhost:5173, запити /api Vite передає на API
```

Інша адреса API: змінна `ZATYSHOK_API_URL`, наприклад `ZATYSHOK_API_URL=http://localhost:8080 npm run dev`.

## Команди

| Команда | Що робить |
|---|---|
| `npm run dev` | сервер розроблення з гарячим оновленням |
| `npm run build` | перевірка типів і збирання в `dist/` |
| `npm test` | модульні й компонентні тести (Vitest, Testing Library, jsdom) |
| `npm run lint` | ESLint |
| `npm run api:types` | оновити `src/api/schema.d.ts` з опису OpenAPI запущеного API |

## Структура

| Шлях | Вміст |
|---|---|
| `src/api` | клієнт API: типи з OpenAPI (`schema.d.ts`), токен доступу і його оновлення, помилки ProblemDetails |
| `src/auth` | вхід, зміна пароля, сесія, ролі й меню |
| `src/app` | маршрути, каркас сторінки, перевірка входу і прав |
| `src/ui` | спільні елементи: поля форм, діалоги, повідомлення |
| `src/features` | сторінки за розділами |
| `src/test` | підроблений API для тестів |

Сесія зберігається в `sessionStorage`: оновлення сторінки її не завершує, а закриття вкладки чи браузера на спільному
комп'ютері рецепції — завершує.
