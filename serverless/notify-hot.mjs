import { createHotEdgeAppHandler } from '../../_platform/vercel-edge/hotEdgeKit.mjs';

export const createNotifyHandler = createHotEdgeAppHandler({
  appCode: 'mininotify',
  renderOrigin: 'https://mininotify-take.onrender.com',
  cachePaths: [
    { test: /^\/api\/(summary|v1\/dashboard|v1\/templates|v1\/reports\/notify-bi|v1\/providers\/health)$/i, ttlSec: 25 },
  ],
  evictKeys: [
    'mininotify:get:/api/summary',
    'mininotify:get:/api/v1/dashboard',
    'mininotify:get:/api/v1/templates',
  ],
});

export default createNotifyHandler();
