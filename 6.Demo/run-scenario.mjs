import assert from 'node:assert/strict';
import { execute } from './demo-client.mjs';

const modules = process.argv.slice(2);
if (modules.length === 0) {
    console.error('사용법: node run-scenario.mjs <모듈> [모듈...]   예: node run-scenario.mjs erp');
    process.exit(2);
}

let failed = 0;
for (const module of modules) {
    const { default: scenario } = await import(`./${module}/scenario.mjs`);
    const check = async (title, action) => {
        try {
            await action();
            console.log(`  ✓ ${title}`);
        } catch (error) {
            failed++;
            console.error(`  ✗ ${title}\n    ${error.message}`);
        }
    };

    const call = async (...args) => {
        const result = await execute(...args);
        assert.ok(result.ok, `${args[1]} ${args[2]} 거래 실패: ${String(result.error).slice(0, 400)}`);
        return result.data;
    };

    const callFail = async (message, ...args) => {
        const result = await execute(...args);
        assert.equal(result.ok, false, `${args[1]} ${args[2]} 거래가 거부되어야 합니다`);
        assert.ok(result.error.includes(message), `오류 메시지에 '${message}'가 필요합니다. 실제: ${String(result.error).slice(0, 400)}`);
    };

    console.log(`[${module}]`);
    await scenario({ assert, check, call, callFail });
}

console.log(failed === 0 ? '모든 점검을 통과했습니다' : `${failed}개 점검이 실패했습니다`);
process.exit(failed === 0 ? 0 : 1);
