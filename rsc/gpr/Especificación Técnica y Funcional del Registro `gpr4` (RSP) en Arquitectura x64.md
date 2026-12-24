### Especificación Técnica y Funcional del Registro gpr4 (RSP) en Arquitectura x64

El diseño de un lenguaje de programación o ensamblador de bajo nivel requiere separar de forma tajante la sintaxis expuesta al usuario (Frontend) y los mecanismos físicos y de codificación dictados por la arquitectura del procesador (Backend). Dentro de la arquitectura de 64 bits (AMD64 / Intel 64), el registro de propósito general identificado en la sintaxis propuesta como  **gpr4**  cumple la función crítica de puntero de pila ( *Stack Pointer* , tradicionalmente denominado RSP, ESP, SP o SPL).  
Este documento ofrece la especificación técnica completa de gpr4, detallando cómo se estructuran sus accesos en el código fuente y de qué manera el compilador y ensamblador deben gestionar sus severas restricciones de hardware y usos implícitos en el silicio.

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

La sintaxis propuesta reemplaza la nomenclatura heterogénea heredada de 16/32 bits por un esquema de indexación numérica homogéneo (gpr0 a gpr15) combinado con un modificador explícito de rango de bits.

##### 1.1 Identificador Principal y Subregistros

En la sintaxis propuesta, el registro  **gpr4**  ofrece las siguientes formas explícitas de acceso según el ancho del operando:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits  
gpr4  (o gpr4:64),64 bits,RSP,Acceso al puntero de pila completo de 64 bits (bits 63..0).  
gpr4:32,32 bits,ESP,Porción de 32 bits inferiores (bits 31..0).  
gpr4:16,16 bits,SP,Porción de 16 bits inferiores (bits 15..0).  
gpr4:8,8 bits,SPL,Byte inferior (bits 7..0). Requiere prefijo REX en la codificación binaria.  
gpr4:8..15,Inválido,No existe,Acceso no permitido.  No existe un byte alto en el índice 4\.

##### 1.2 Singularidad Sintáctica: Inexistencia de gpr4:8..15

A diferencia de gpr0 (RAX), gpr1 (RCX), gpr2 (RDX) y gpr3 (RBX), los cuales disponen de subregistros de byte alto heredados (AH, CH, DH, BH respectivamente), el registro gpr4  **no posee un subregistro para los bits 15..8** .  
En la arquitectura x86/x64, el código de registro 100 (4) en ausencia de prefijo REX se interpretaba históricamente como AH solo si se trataba de una instrucción de byte. Sin embargo, al introducir la extensión de 64 bits y el prefijo REX, el índice 4 de byte pasó a direccionar uniformemente el byte bajo SPL (gpr4:8). Por ende, cualquier intento de escribir o leer gpr4:8..15 debe ser marcado por el parser del Frontend como un  **error de sintaxis o tipo** .

#### 2\. Backend: Codificación Binaria y Mecánica de Silicio

La capa del ensamblador y del generador de código debe mapear las instrucciones escritas en la sintaxis gpr4 a los formatos binarios y reglas operativas del microprocesador x64.

##### 2.1 Codificación Binaria Interna

En el código máquina de x64, dentro de los campos reg o r/m del byte ModR/M, así como en la estructura SIB ( *Scale-Index-Base* ), el registro gpr4 está codificado internamente mediante la combinación de 3 bits  **100**  (índice 4).

##### 2.2 Restricción Crítica en Direccionamiento SIB (Prohibición como Índice)

El hardware de x64 impone una restricción estructural única sobre gpr4:

* **gpr4**  **como Base** : Puede actuar sin problemas como registro base en expresiones de memoria (por ejemplo, gpr4 \+ 0x10).  
* **gpr4**  **como Índice** :  **PROHIBIDO.**  En la codificación del byte SIB, el valor 100 en el campo  *Index*  está reservado por el hardware para indicar "sin registro índice". Intentar usar gpr4 multiplicado por una escala (por ejemplo, gpr0 \+ gpr4\*4) no es codificable en la arquitectura. El compilador debe emitir un error o reordenar los registros.

##### 2.3 Reglas de Modificación de Bits en Silicio

1. **Escritura en**  **gpr4:32** : La ALU aplica  **extensión a cero automática**  en los bits superiores 63..32.  
2. **Escritura en**  **gpr4:16**  **y**  **gpr4:8** : Mantiene  **intactos**  los bits 63..16 y 63..8 respectivamente.  
3. **Requisito REX para**  **gpr4:8** : La codificación de gpr4:8 exige la inclusión de un prefijo REX (incluso un REX neutro 0x40) para indicar que se direcciona el byte bajo SPL y no el antiguo mapa de registros.

##### 2.4 Usos Implícitos del Hardware (Gestión de Pila)

gpr4 es el registro físicamente vinculado a las instrucciones de control de flujo y manipulación de pila:

1. **PUSH**  **y**  **POP** : PUSH decrementa automáticamente gpr4 en 8 bytes (en modo de 64 bits) y escribe en la memoria apuntada por gpr4. POP lee de la memoria apuntada por gpr4 e incrementa gpr4 en 8 bytes.  
2. **CALL**  **y**  **RET** : CALL decrementa gpr4 en 8 y deposita la dirección de retorno (RIP). RET extrae la dirección de retorno desde gpr4 e incrementa gpr4 en 8\.  
3. **ENTER**  **y**  **LEAVE** : Manipulan gpr4 y gpr5 (RBP) para construir y destruir marcos de pila ( *stack frames* ).  
4. **Interrupciones y Excepciones** : Cuando la CPU atiende una interrupción o excepción, la Unidad de Control utiliza gpr4 para conmutar la pila y salvar el estado del procesador (SS, RSP, RFLAGS, CS, RIP).

##### 2.5 Convención de Llamadas (ABI) e Alineación de Pila

Tanto en  *System V AMD64 ABI*  (Linux/macOS) como en  *Microsoft x64 ABI*  (Windows):

* **Alineación a 16 bytes** : gpr4  **debe estar alineado a un límite de 16 bytes**  justo antes de ejecutar una instrucción CALL. Como CALL introduce una dirección de retorno de 8 bytes en la pila, al entrar a la función llamada gpr4 estará desalineado por 8 bytes (gpr4 % 16 \== 8).  
* **Preservación de Estado** : gpr4 es un registro conservado por el llamado ( *callee-saved* ); una función debe restaurar gpr4 a su valor exacto previo antes de retornar.

