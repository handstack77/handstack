// node signassembly.js false
// node signassembly.js true
// node signassembly.js true --allow-unsigned

const fs = require('fs');
const path = require('path');

const targetFiles = [
    '3.Infrastructure/HandStack.Core/HandStack.Core.csproj',
    '3.Infrastructure/HandStack.Data/HandStack.Data.csproj',
    '3.Infrastructure/HandStack.Web/HandStack.Web.csproj'
];

function extractKeyFilePath(content) {
    const regex = /<AssemblyOriginatorKeyFile>\s*([^<]+)\s*<\/AssemblyOriginatorKeyFile>/i;
    const match = content.match(regex);
    return match ? match[1].trim() : null;
}

function checkSnkFileExists(projectFilePath, keyFilePath) {
    if (!keyFilePath) {
        return { exists: false, resolvedPath: null };
    }

    let resolvedPath;

    if (path.isAbsolute(keyFilePath) == true) {
        resolvedPath = keyFilePath;
    } else {
        const projectDir = path.dirname(projectFilePath);
        resolvedPath = path.resolve(projectDir, keyFilePath);
    }

    const exists = fs.existsSync(resolvedPath);

    return { exists, resolvedPath };
}

const signAssemblyRegex = /<SignAssembly>\s*(true|false)\s*<\/SignAssembly>/i;

function planUpdate(filePath, enableSigning, allowUnsigned) {
    const fullPath = path.join(process.cwd(), filePath);

    if (!fs.existsSync(fullPath)) {
        return { error: `.csproj 파일을 찾을 수 없습니다: ${filePath}` };
    }

    const content = fs.readFileSync(fullPath, 'utf8');
    if (!signAssemblyRegex.test(content)) {
        return { error: `<SignAssembly> 태그를 찾을 수 없습니다: ${filePath}` };
    }

    if (enableSigning == true) {
        const keyFilePath = extractKeyFilePath(content);
        const { exists, resolvedPath } = checkSnkFileExists(fullPath, keyFilePath);
        if (!exists) {
            const reason = keyFilePath ? `.snk 파일을 찾을 수 없습니다: ${resolvedPath}` : `<AssemblyOriginatorKeyFile> 설정이 없습니다: ${filePath}`;
            if (allowUnsigned == true) {
                return { skip: `[경고] ${reason} (--allow-unsigned 이므로 서명 없이 진행합니다)` };
            }

            return { error: `${reason} 서명 키가 없으면 서명되지 않은 어셈블리가 만들어집니다. 키를 준비하거나 --allow-unsigned 를 지정하세요.` };
        }

        console.log(`[정보] .snk 파일 경로: ${resolvedPath}`);
    }

    const newValueString = enableSigning ? 'True' : 'False';
    return { fullPath, filePath, newContent: content.replace(signAssemblyRegex, `<SignAssembly>${newValueString}</SignAssembly>`), newValueString };
}

const arg = process.argv[2];
const allowUnsigned = process.argv.slice(3).some(item => item.toLowerCase() === '--allow-unsigned');

if (!arg || (arg.toLowerCase() !== 'true' && arg.toLowerCase() !== 'false')) {
    console.error('오류: 매개변수가 잘못되었습니다.');
    console.error('사용법: node signassembly.js true [--allow-unsigned] 또는 node signassembly.js false');
    process.exit(1);
}

const enableSigning = arg.toLowerCase() === 'true';

console.log(`어셈블리 서명을 [${enableSigning ? '활성화(True)' : '비활성화(False)'}]합니다...`);
console.log('--------------------------------------------------');

const plans = [];
const errors = [];

targetFiles.forEach(file => {
    const platformSpecificPath = file.replace(/\\/g, path.sep);
    const plan = planUpdate(platformSpecificPath, enableSigning, allowUnsigned);
    if (plan.error) {
        errors.push(plan.error);
    } else if (plan.skip) {
        console.warn(plan.skip);
    } else {
        plans.push(plan);
    }
});

if (errors.length > 0) {
    errors.forEach(message => console.error(`[오류] ${message}`));
    console.log('--------------------------------------------------');
    console.error('서명 설정을 변경하지 않았습니다.');
    process.exit(1);
}

let writeFailed = false;
plans.forEach(plan => {
    try {
        fs.writeFileSync(plan.fullPath, plan.newContent, 'utf8');
        console.log(`[성공] ${plan.filePath} 파일의 <SignAssembly> 값을 ${plan.newValueString}로 변경했습니다.`);
    } catch (error) {
        writeFailed = true;
        console.error(`[오류] ${plan.filePath} 파일 처리 중 오류 발생:`, error.message);
    }
});

console.log('--------------------------------------------------');
if (writeFailed) {
    console.error('일부 파일을 변경하지 못했습니다.');
    process.exit(1);
}

console.log('모든 작업이 완료되었습니다.');
