import { createServer } from 'node:http';

const port = Number(process.env.CARRIER_PORT || 8499);
const bookings = new Map();

const reply = (response, statusCode, body) => {
    response.writeHead(statusCode, { 'Content-Type': 'application/json; charset=utf-8' });
    response.end(JSON.stringify(body));
};

const server = createServer(async (request, response) => {
    if (request.method !== 'POST' || request.url !== '/bookings') {
        reply(response, 404, { message: 'POST /bookings로 요청하세요' });
        return;
    }

    let text = '';
    for await (const chunk of request) {
        text += chunk;
        if (text.length > 10000) {
            reply(response, 413, { message: '요청이 너무 큽니다' });
            return;
        }
    }

    let order;
    try {
        order = JSON.parse(text);
    }
    catch {
        reply(response, 400, { message: 'JSON 형식이 올바르지 않습니다' });
        return;
    }

    const key = request.headers['idempotency-key'];
    if (!key || !order.orderNo || !(order.qty > 0)) {
        reply(response, 400, { message: 'Idempotency-Key, orderNo, qty가 필요합니다' });
        return;
    }

    if (bookings.has(key) === false) {
        bookings.set(key, { carrierName: '데모택배', trackingNo: `DT${Date.now()}${String(bookings.size + 1).padStart(3, '0')}` });
        console.log(`예약 ${order.orderNo} ${order.partnerName} ${order.qty}개 -> ${bookings.get(key).trackingNo}`);
    }

    reply(response, 200, bookings.get(key));
});

server.listen(port, '127.0.0.1', () => console.log(`운송사 모의 서버: http://localhost:${port}/bookings`));
