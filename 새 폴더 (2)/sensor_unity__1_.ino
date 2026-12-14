/* ============================================================
 *  실습 — 내 센서로 유니티 움직이기
 *
 *  센서가 무엇이든 0.00 ~ 1.00 숫자 하나로 바꿔서 PC 로 보낸다.
 *  유니티는 그 숫자만 받으므로, 센서를 바꿔도 유니티 코드는 그대로다.
 *
 *    내 센서 → readInput() → 0.00 ~ 1.00 → 시리얼 → 유니티
 *
 *  보내는 줄 (9600)
 *      level,raw
 *      0.42,18.3
 *
 *    level  0.00 ~ 1.00  — 유니티가 쓰는 값
 *    raw    센서의 원래 값 — 사람이 눈으로 확인하는 값
 *
 *  ───────────────────────────────────────────────
 *  보드 : Arduino Uno
 *
 *  배선 — 내 센서가 아래 넷 중 어느 줄인지 찾아 꽂는다
 *    디지털 센서   ── D2
 *    초음파        ── Trig D3 / Echo D4
 *    아날로그 센서 ── A0
 *    MPU6050       ── SDA A4 / SCL A5
 *
 *  배선 — LED (선택)
 *    2핀 스트립을 2N2222 회로로 D9 에
 *
 *  ※ 저항이 변하는 센서(FSR, 플렉스, 불꽃 광다이오드)는
 *    10kΩ 분압이 필요하다. 그냥 꽂으면 값이 안 나온다.
 *        5V ── 센서 ──┬── A0
 *                     │
 *                   10kΩ
 *                     │
 *                    GND
 *
 *  ※ 유니티와 연결할 때는 시리얼 모니터를 닫을 것.
 *    포트는 한 번에 한 프로그램만 쓸 수 있다.
 * ============================================================ */


/* ============================================================
 *  여기만 바꾼다
 * ============================================================ */

#define SENSOR  6        //  1  PIR 모션
                         //  2  초음파 HC-SR04
                         //  3  적외선 TCRT5000
                         //  4  터치 TTP223
                         //  5  압력 FSR402
                         //  6  플렉스
                         //  7  온습도 DHT22
                         //  8  마이크 MAX9814
                         //  9  기울기 MPU6050
                         // 10  불꽃 감지

#define USE_LED  1       // D9 에 LED 를 달았으면 1


/* ============================================================
 *  아래부터는 공통. 처음에는 손대지 않아도 된다.
 * ============================================================ */

#define PIN_D    2       // 디지털 센서
#define PIN_TRIG 3       // 초음파
#define PIN_ECHO 4
#define PIN_A   A0       // 아날로그 센서
#define PIN_LED  9

#define SEND_MS  50      // 초당 20번
#define SMOOTH  0.30f    // 다른 센서 모드의 기존 평활화 계수
#define FLEX_EMA_ALPHA 0.20f

float level = 0.0f;      // 0.00 ~ 1.00 — 유니티로 가는 값
float raw   = 0.0f;      // 센서의 원래 값 — 눈으로 보는 값
bool hasLevelSample = false;

unsigned long lastSend = 0;

float mapf(float v, float zero, float one);


/* ============================================================
 *  센서 — 여기서 0.0 ~ 1.0 을 만든다
 *
 *  자기 센서의 블록만 보면 된다.
 *  값이 0 이나 1 에 붙어 있으면 그 블록의 두 숫자를 고친다.
 *  시리얼 모니터(9600)에 지금 값이 찍히므로 그걸 보고 맞춘다.
 *
 *  ※ 아두이노의 아날로그 값은 0~1023 이다.
 * ============================================================ */

/* ---------- 1. PIR 모션 ---------- */
#if SENSOR == 1
#define HOLD_MS 2500
unsigned long motionAt = 0;

void setupSensor() { pinMode(PIN_D, INPUT); }

float readInput() {
  int v = digitalRead(PIN_D);
  raw = v;
  if (v == HIGH) motionAt = millis();
  return (millis() - motionAt < HOLD_MS) ? 1.0f : 0.0f;
}
const char* SENSOR_NAME = "PIR";


/* ---------- 2. 초음파 HC-SR04 ---------- */
#elif SENSOR == 2
#define NEAR_CM   5.0f          // 이보다 가까우면 1.00
#define FAR_CM   40.0f          // 이보다 멀면 0.00

void setupSensor() {
  pinMode(PIN_TRIG, OUTPUT);
  pinMode(PIN_ECHO, INPUT);
}

float readInput() {
  digitalWrite(PIN_TRIG, LOW);   delayMicroseconds(2);
  digitalWrite(PIN_TRIG, HIGH);  delayMicroseconds(10);
  digitalWrite(PIN_TRIG, LOW);

  long us = pulseIn(PIN_ECHO, HIGH, 25000);
  if (us == 0) return level;               // 못 받은 회차는 버린다

  raw = us * 0.0343f / 2.0f;               // 소리가 왕복했으므로 절반
  return mapf(raw, FAR_CM, NEAR_CM);
}
const char* SENSOR_NAME = "ULTRASONIC";


/* ---------- 3. 적외선 TCRT5000 ---------- */
#elif SENSOR == 3
#define FAR_VALUE  800
#define NEAR_VALUE 200

void setupSensor() { }

float readInput() {
  raw = analogRead(PIN_A);
  return mapf(raw, FAR_VALUE, NEAR_VALUE);
}
const char* SENSOR_NAME = "TCRT5000";


/* ---------- 4. 터치 TTP223 ---------- */
#elif SENSOR == 4
#define ACTIVE_HIGH 1

void setupSensor() { pinMode(PIN_D, INPUT); }

float readInput() {
  int v = digitalRead(PIN_D);
  raw = v;
  bool on = ACTIVE_HIGH ? (v == HIGH) : (v == LOW);
  return on ? 1.0f : 0.0f;
}
const char* SENSOR_NAME = "TOUCH";


/* ---------- 5. 압력 FSR402 ---------- */
#elif SENSOR == 5
#define IDLE_VALUE  80          // 안 눌렀을 때 값
#define HARD_VALUE 650          // 제일 세게 눌렀을 때 값

void setupSensor() { }

float readInput() {
  raw = analogRead(PIN_A);
  return mapf(raw, IDLE_VALUE, HARD_VALUE);
}
const char* SENSOR_NAME = "FSR402";


/* ---------- 6. 플렉스 ---------- */
#elif SENSOR == 6
#define FLEX_BENT_RAW 45        // 기존 180~450 구간을 중심 315 기준으로 2배 확장
#define FLEX_FLAT_RAW 585       // 동일 raw 변화에 대한 level 변화량을 절반으로 조정

float deadZone = 0.02f;        // 이보다 작은 정규화 변화는 무시
float lastAcceptedLevel = 0.0f;
bool hasAcceptedLevel = false;

void setupSensor() { }

float readInput() {
  raw = analogRead(PIN_A);
  return mapf(raw, FLEX_BENT_RAW, FLEX_FLAT_RAW);
}
const char* SENSOR_NAME = "FLEX";


/* ---------- 7. 온습도 DHT22 ---------- */
#elif SENSOR == 7
#include <DHT.h>                // 라이브러리 매니저에서 DHT sensor library 설치
#define DRY_HUMI  30.0f
#define WET_HUMI  80.0f
#define READ_MS 2000            // DHT22 는 2초에 한 번만 읽을 수 있다

DHT dht(PIN_D, DHT22);
unsigned long lastRead = 0;

void setupSensor() { dht.begin(); raw = 55.0f; }

float readInput() {
  if (millis() - lastRead > READ_MS) {
    lastRead = millis();
    float h = dht.readHumidity();
    if (!isnan(h)) raw = h;
  }
  return mapf(raw, DRY_HUMI, WET_HUMI);
}
const char* SENSOR_NAME = "DHT22";


/* ---------- 8. 마이크 MAX9814 ---------- */
#elif SENSOR == 8
#define SAMPLE_MS  14
#define HEADROOM   15
#define SPAN      120
#define FALL      0.07f

int   noiseFloor = 30;
float held = 0.0f;

int amplitude() {
  int lo = 1023, hi = 0;
  unsigned long until = millis() + SAMPLE_MS;
  while (millis() < until) {
    int s = analogRead(PIN_A);
    if (s < lo) lo = s;
    if (s > hi) hi = s;
  }
  return hi - lo;
}

void setupSensor() {
  // 켤 때 1초 동안 주변 소음을 재서 기준으로 삼는다. 조용히 할 것.
  int worst = 0;
  for (int i = 0; i < 70; i++) {
    int a = amplitude();
    if (a > worst) worst = a;
  }
  noiseFloor = worst;
}

float readInput() {
  raw = amplitude();
  float now = mapf(raw, noiseFloor + HEADROOM, noiseFloor + HEADROOM + SPAN);
  // 커질 때는 즉시, 작아질 때는 천천히. 소리는 순간순간 0 을 지나간다.
  if (now > held) held = now;
  else            held = max(held - FALL, 0.0f);
  return held;
}
const char* SENSOR_NAME = "MIC";


/* ---------- 9. 기울기 MPU6050 ---------- */
#elif SENSOR == 9
#include <Wire.h>
#define MPU 0x68
#define DEAD_DEG  6.0f
#define MAX_DEG  45.0f

void setupSensor() {
  Wire.begin();
  delay(100);

  Wire.beginTransmission(MPU);
  Wire.write(0x6B);  Wire.write(0x00);     // 잠자기 해제
  byte err = Wire.endTransmission(true);

  // 0 이면 응답한 것이다. # 으로 시작하므로 유니티는 무시한다.
  Serial.print("# MPU 응답 err=");
  Serial.println(err);
  delay(100);
}

float readInput() {
  Wire.beginTransmission(MPU);
  Wire.write(0x3B);                        // 가속도 첫 레지스터
  if (Wire.endTransmission(false) != 0) return level;

  uint8_t n = Wire.requestFrom((uint8_t)MPU, (uint8_t)6, (uint8_t)true);
  if (n < 6) return level;

  // 상위·하위 바이트를 따로 읽는다.
  // 한 줄에 합치면 읽는 순서가 보장되지 않는다.
  int16_t xh = Wire.read(), xl = Wire.read();
  int16_t yh = Wire.read(), yl = Wire.read();
  int16_t zh = Wire.read(), zl = Wire.read();

  float ax = (float)(int16_t)((xh << 8) | xl);
  float ay = (float)(int16_t)((yh << 8) | yl);
  float az = (float)(int16_t)((zh << 8) | zl);

  // 중력이 세로축에서 얼마나 벗어났는지 = 기울어진 정도
  raw = atan2(sqrt(ax * ax + ay * ay), fabs(az)) * 57.2958f;
  return mapf(raw, DEAD_DEG, MAX_DEG);
}
const char* SENSOR_NAME = "MPU6050";


/* ---------- 10. 불꽃 감지 ---------- */
#elif SENSOR == 10
#define QUIET_VALUE 100
#define FLAME_VALUE 500

void setupSensor() { }

float readInput() {
  raw = analogRead(PIN_A);
  return mapf(raw, QUIET_VALUE, FLAME_VALUE);
}
const char* SENSOR_NAME = "FLAME";

#else
#error "SENSOR 는 1 부터 10 사이여야 합니다"
#endif


/* 두 기준점 사이를 0.0 ~ 1.0 으로 펼친다.
   zero 가 one 보다 커도 된다. 값이 내려갈 때 커지는 센서를 위해서다. */
float mapf(float v, float zero, float one) {
  if (one == zero) return 0.0f;
  float t = (v - zero) / (one - zero);
  return constrain(t, 0.0f, 1.0f);
}


/* ============================================================
 *  준비
 * ============================================================ */

void setup() {
  Serial.begin(9600);

#if USE_LED
  pinMode(PIN_LED, OUTPUT);
#endif

  setupSensor();

  // # 으로 시작하는 줄은 유니티가 무시한다. 사람만 읽는 줄이다.
  Serial.print("# sensor ");
  Serial.println(SENSOR_NAME);
  Serial.println("# level,raw");
}


/* ============================================================
 *  매 장면
 * ============================================================ */

void loop() {
  if (millis() - lastSend < SEND_MS) return;
  lastSend = millis();

  float normalizedLevel = readInput();     // ← 센서가 뭐든 여기서 0.0 ~ 1.0 이 된다
  normalizedLevel = 1.0f - normalizedLevel;

  // 플렉스 센서는 작은 움직임을 완화하되 양 끝의 완전 폄/굽힘은 유지한다.
#if SENSOR == 6
  if (!hasAcceptedLevel || fabsf(normalizedLevel - lastAcceptedLevel) >= deadZone) {
    lastAcceptedLevel = normalizedLevel;
    hasAcceptedLevel = true;
  } else {
    normalizedLevel = lastAcceptedLevel;
  }
#endif

  // EMA로 남은 급격한 변화를 부드럽게 한다.
  float alpha = SMOOTH;
#if SENSOR == 6
  alpha = FLEX_EMA_ALPHA;
#endif

  if (!hasLevelSample) {
    level = normalizedLevel;
    hasLevelSample = true;
  } else {
    level = level * (1.0f - alpha) + normalizedLevel * alpha;
  }

  level = constrain(level, 0.0f, 1.0f);

#if USE_LED
  analogWrite(PIN_LED, (int)(level * 255));
#endif

  Serial.print(level, 2);
  Serial.print(",");
  Serial.println(raw, 1);
}
